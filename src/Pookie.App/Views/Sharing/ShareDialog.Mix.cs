using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal TextBlock MixLinkPlaceholder = null!;
    internal bool MixShareLoading, mixLockPublic;
    private Task? mixPrivacyWrite;
    private bool ActionsShown = true;
    internal readonly AnimationClock ActionsFade = PlaylistDialogContent.CreateResizeClock();

    private void SetMixLock(bool showOpen, bool animate)
    {
        if (mixLockPublic == showOpen) return;
        mixLockPublic = showOpen;
        foreach (var icon in new[] { MixLockClosed, MixLockOpen })
            icon.Transitions = animate ? [Transition.Create(UIElement.OpacityProperty, 160, Easing.CubicBezier(.77, 0, .175, 1))] : [];
        MixLockOpen.Opacity = showOpen ? 1 : 0;
        MixLockClosed.Opacity = showOpen ? 0 : 1;
    }

    private bool OwnsMix(SoundCloudPlaylist mix) => context.User() is { Id: > 0 } user && mix.MadeFor?.Id == user.Id;

    private void RefreshMixShareControls(bool opening)
    {
        var mix = Target?.Playlist;
        var system = mix is { IsSystemMix: true };
        MixLinkPlaceholder.IsVisible = system && LinkUri == null;
        MixLinkPlaceholder.Text = MixShareLoading ? UiText.Get("share.link.checkingAccess") : mix?.IsPublic == false
            ? UiText.Get("share.link.publicDisabled") : UiText.Get("share.link.unavailable");
        var canShare = !system || LinkUri != null;
        var allowMessages = !system || context.User() != null && context.Api.Session != null;
        // A direct IsEnabled assignment removes the tab's selection binding.
        Tabs[1].SetCurrentValue(UIElement.IsEnabledProperty, canShare && allowMessages && Tab.Value != 1);
        // Keep the last confirmed visibility while a mix privacy request is pending.
        if (opening || !system || !MixShareLoading)
            SetShareActionsVisible(canShare, allowMessages, animate: system && !opening && Dialog.IsOpen);
        Tabs[2].IsVisible = !system;
    }

    private void SetShareActionsVisible(bool show, bool allowMessages, bool animate)
    {
        var tab = Tabs[1];
        if (animate && ActionsShown == show)
        {
            tab.IsVisible = allowMessages && DestinationsPanel.IsVisible;
            return;
        }
        ActionsFade.Stop();
        ActionsShown = show;
        var target = show ? 1d : 0d;
        var from = DestinationsPanel.Opacity;
        void SetOpacity(double value) => tab.Opacity = DestinationsPanel.Opacity = value;
        void SetVisible(bool visible)
        {
            DestinationsPanel.IsVisible = visible;
            tab.IsVisible = visible && allowMessages;
        }
        if (!animate || from == target)
        {
            SetOpacity(target);
            SetVisible(show);
            return;
        }

        SetVisible(true);
        ActionsFade.TickCallback = t => SetOpacity(from + (target - from) * t);
        ActionsFade.CompletedCallback = () =>
        {
            SetOpacity(target);
            SetVisible(show);
            FitShareContent();
        };
        ActionsFade.Start();
    }

    private async Task LoadMixSharingAsync(string urn, long generation, CancellationToken token)
    {
        try
        {
            if (mixPrivacyWrite is { } pending)
            {
                // A reopened dialog must see the result of the already submitted change.
                try { await pending.WaitAsync(token); }
                catch (Exception) when (pending.IsFaulted) { }
            }
            var currentMix = await context.Api.GetMixForSharingAsync(urn, token);
            if (context.Disposed() || generation != Generation) return;
            Target = LibraryData.FromPlaylist(currentMix);
            Author.Text = currentMix.MadeFor?.Username ?? currentMix.User?.Username ?? Target.Subtitle;
            LinkUri = PlaylistSharing.ShareUri(currentMix);
            MixShareLoading = false; RefreshPrivateShare(); RefreshLink();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (context.Disposed() || generation != Generation) return;
            MixShareLoading = false;
            if (Target?.Playlist is { } previous) Target = Target with { Playlist = previous with { IsPublic = null } };
            LinkUri = null; RefreshPrivateShare(); RefreshLink(); SetShareMessage(context.FriendlyError(error));
        }
    }

    private async Task ChangeMixSharingAsync(bool selected)
    {
        if (AccessAction != (selected ? ShareAccessAction.PublishMix : ShareAccessAction.HideMix) ||
            !AccessButton.IsEnabled || mixPrivacyWrite != null || MixShareLoading || Target?.Playlist is not { IsSystemMix: true } mix ||
            !OwnsMix(mix) || mix.IsPublic == selected || context.Api.Session == null || context.Api.Transport is not { } transport) return;
        AccessPopup?.Close();
        var generation = Generation;
        var updated = mix with { IsPublic = selected };
        LinkUri = null;
        MixShareLoading = true;
        RefreshPrivateShare(); RefreshLink();
        try
        {
            mixPrivacyWrite = transport.SetSystemPlaylistPublicAsync(mix.Urn, selected, context.Lifetime);
            await mixPrivacyWrite;
            if (context.Disposed() || generation != Generation) return;
            Target = LibraryData.FromPlaylist(updated);
            SetMixLock(selected, animate: true);
            LinkUri = PlaylistSharing.ShareUri(updated);
            MixShareLoading = false;
            RefreshLink();
        }
        catch (Exception error)
        {
            if (context.Disposed() || generation != Generation) return;
            Target = LibraryData.FromPlaylist(mix);
            await LoadMixSharingAsync(mix.Urn, generation, Request!.Token);
            if (!context.Disposed() && generation == Generation) SetShareMessage(context.FriendlyError(error));
        }
        finally
        {
            mixPrivacyWrite = null;
            if (!context.Disposed()) RefreshPrivateShare();
        }
    }
}
