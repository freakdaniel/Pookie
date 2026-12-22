using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal StackPanel PrivatePanel = null!;
    internal InAppPopup? AccessPopup;
    internal FrameworkElement DestinationsPanel = null!;
    internal TextBlock PrivateTitle = null!, PrivateHint = null!;
    private Image PrivateIcon = null!;
    internal Button AccessButton = null!, AccessConfirm = null!, AccessCancel = null!;
    internal ShareAccessAction AccessAction;
    internal TextBlock AccessTitle = null!, AccessMessage = null!, AccessLabel = null!;
    internal Image ResetIcon = null!, MixLockClosed = null!, MixLockOpen = null!;
    internal bool PrivateLoading, SecretResetting;
    private TaskCompletionSource? SecretResetCompletion;

    private Button ShareAccessButton()
    {
        var icons = new Grid().Columns("*").Rows("*").Width(20).Height(20).IsHitTestVisible(false).Children(
            ResetIcon = Icons.View("arrows-clockwise", 20).Column(0).Row(0),
            MixLockClosed = Icons.View("lock-simple", 20).Column(0).Row(0).IsVisible(false),
            MixLockOpen = Icons.View("lock-simple-open", 20).Column(0).Row(0).Opacity(0).IsVisible(false));
        AccessButton = TrackButtons.Icon(icons, ToggleAccessMenu,
            TrackButtons.Text, 48).Hint(UiText.Get("share.link.resetSecret")).IsVisible(false);
        ((MaterialTrackButton)AccessButton).UseListStateLayer();
        return AccessButton;
    }

    private FrameworkElement SharePrivateView()
    {
        PrivateHint = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        return PrivatePanel = new StackPanel().Vertical().Spacing(10).IsVisible(false).Children(
            new StackPanel().Horizontal().Spacing(8).Children(PrivateIcon = Icons.View("lock-simple", 16, TextAppearance.Secondary),
                PrivateTitle = new TextBlock().SemiBold().FontSize(13)), PrivateHint);
    }

    internal void ToggleAccessMenu()
    {
        if (AccessPopup?.IsOpen == true) { AccessPopup.Close(); return; }
        if (!Dialog.IsOpen || !AccessButton.IsVisible || !AccessButton.IsEnabled) return;
        if (AccessPopup == null)
        {
            AccessCancel = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.cancel")).FontSize(13),
                () => AccessPopup!.Close(), TrackButtons.Text);
            AccessConfirm = TrackButtons.Action(AccessLabel = new TextBlock().FontSize(13).SemiBold().Foreground(TrackButtons.OnPrimary),
                ConfirmAccess, TrackButtons.Filled);
            var card = new GlassCard { HoverEnabled = false }.Width(320).Background(PopupAppearance.Surface).BorderThickness(1)
                .BorderBrush(TrackButtons.TonalSurface).CornerRadius(20).Padding(20).Child(
                    new StackPanel().Vertical().Spacing(16).Children(
                        AccessTitle = new TextBlock().FontSize(16).SemiBold().TextWrapping(TextWrapping.Wrap),
                        AccessMessage = new TextBlock()
                            .FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap),
                        new StackPanel().Horizontal().Spacing(8).Right().Children(AccessCancel, AccessConfirm)));
            AccessPopup = new InAppPopup { Dismissing = () => AccessAction = ShareAccessAction.None };
            AccessPopup.InitializePopup(card, () => AccessButton.Bounds, () => MenuPlacement.Below, alignCenter: true);
        }
        AccessAction = Target?.Playlist is { IsSystemMix: true } mix
            ? mix.IsPublic == true ? ShareAccessAction.HideMix : ShareAccessAction.PublishMix
            : ShareAccessAction.ResetSecret;
        (AccessTitle.Text, AccessMessage.Text, AccessLabel.Text) = AccessAction switch
        {
            ShareAccessAction.PublishMix => (UiText.Get("share.link.confirmEnablePublic"), UiText.Get("share.mix.enablePublicDescription"), UiText.Get("common.open")),
            ShareAccessAction.HideMix => (UiText.Get("share.link.confirmDisablePublic"), UiText.Get("share.mix.confirmPrivateDescription"), UiText.Get("share.link.disable")),
            _ => (UiText.Get("share.link.confirmResetSecret"), UiText.Get("share.link.confirmResetDescription"), UiText.Get("common.reset"))
        };
        AccessPopup.ShowPopup(AccessButton, AccessCancel);
    }

    internal void ConfirmAccess()
    {
        if (AccessPopup?.IsOpen != true || !AccessButton.IsEnabled) return;
        if (AccessAction == ShareAccessAction.ResetSecret) context.Run(ResetSecretAsync);
        else if (AccessAction is ShareAccessAction.PublishMix or ShareAccessAction.HideMix)
            context.Run(() => ChangeMixSharingAsync(AccessAction == ShareAccessAction.PublishMix));
    }

    private bool HandleShareAccessKey(KeyEventArgs e)
    {
        if (AccessPopup?.IsOpen != true) return false;
        if (e.Key == Key.Escape) { AccessPopup.Close(); e.Handled = true; }
        else if (e.Key == Key.Tab)
        {
            (AccessCancel.IsFocused ? AccessConfirm : AccessCancel).Focus(); e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (AccessConfirm.IsFocused) ConfirmAccess(); else AccessPopup.Close();
            e.Handled = true;
        }
        return true;
    }

    private void RefreshPrivateShare(bool opening = false)
    {
        if (PrivatePanel == null) return;
        var playlist = Target?.Playlist;
        var mix = ui.IsSystemCollection(Target);
        var isPrivate = !mix && playlist?.IsPrivate == true;
        PrivatePanel.IsVisible = isPrivate || mix && playlist?.IsPublic != null;
        if (PrivatePanel.IsVisible)
        {
            var publicMix = mix && playlist?.IsPublic == true;
            PrivateIcon.Source = Icons.Source(publicMix ? "globe" : "lock-simple", TextAppearance.Secondary);
            PrivateTitle.Text = mix ? publicMix ? UiText.Get("share.mix.public") : UiText.Get("share.mix.private") : UiText.Get("share.link.secret");
            PrivateHint.Text = !mix ? UiText.Get("share.playlist.secretDescription") :
                publicMix ? UiText.Get("share.mix.publicDescription") :
                OwnsMix(playlist!) ? UiText.Get("share.mix.enablePublicHint") :
                UiText.Get("share.mix.privateDescription");
        }
        RefreshMixShareControls(opening);
        ResetIcon.IsVisible = !mix;
        MixLockClosed.IsVisible = MixLockOpen.IsVisible = mix;
        if (mix) SetMixLock(playlist!.IsPublic == true, animate: false);
        var owner = isPrivate && context.User() is { } ownerUser && playlist?.User?.Id == ownerUser.Id && context.Api.Session != null && !context.Demo;
        AccessButton.IsVisible = mix ? OwnsMix(playlist!) : owner;
        AccessButton.IsEnabled = AccessButton.IsVisible && (mix
            ? playlist?.IsPublic != null && !MixShareLoading && mixPrivacyWrite == null && !context.Demo &&
                context.Api.Transport?.Supports(SoundCloudTransportCapabilities.SystemPlaylistPrivacy) == true
            : !PrivateLoading && !SecretResetting && LinkUri != null);
        AccessButton.Hint(mix ? playlist?.IsPublic == true ? UiText.Get("share.link.disablePublic") : UiText.Get("share.link.enablePublic") : UiText.Get("share.link.resetSecret"));
        if (!AccessButton.IsVisible) AccessPopup?.Close(true, false);
        FitShareContent();
    }

    internal async Task<SoundCloudPlaylist> FetchPlaylistAsync(SoundCloudPlaylist playlist, CancellationToken token)
    {
        if (SecretResetCompletion is { } pendingReset) await pendingReset.Task.WaitAsync(token);
        var secret = playlist.User?.Id == context.User()?.Id ? null : PlaylistSharing.Token(playlist);
        return await context.Api.GetPlaylistForSharingAsync(playlist.Id, token, secret);
    }

    private async Task ResolveSharePlaylistAsync(SoundCloudPlaylist playlist, long generation, CancellationToken token)
    {
        try
        {
            var resolved = await FetchPlaylistAsync(playlist, token);
            if (context.Disposed() || generation != Generation) return;
            Target = LibraryData.FromPlaylist(resolved); LinkUri = PlaylistSharing.ShareUri(resolved);
            PrivateLoading = false; RefreshPrivateShare(); RefreshLink();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (context.Disposed() || generation != Generation) return;
            PrivateLoading = false; RefreshPrivateShare(); RefreshLink(); SetShareMessage(context.FriendlyError(error));
        }
    }

    internal async Task ResetSecretAsync()
    {
        if (SecretResetting || PrivateLoading || AccessAction != ShareAccessAction.ResetSecret ||
            Target?.Playlist is not { IsPrivate: true } playlist || context.User() is not { } user ||
            playlist.User?.Id != user.Id || context.Api.Session is not { } session || context.Demo) return;
        AccessPopup?.Close();
        var generation = Generation;
        bool Current() => !context.Disposed() && generation == Generation && context.Api.Session == session;
        SecretResetting = true; SecretResetCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously); LinkUri = null;
        RefreshLink(); RefreshPrivateShare(); SetShareMessage(UiText.Get("share.link.updating"));
        try
        {
            // A submitted reset must not be replayed or cancelled by closing the dialog.
            var updated = await context.Api.ResetPlaylistSecretAsync(user.Id, playlist.Id, context.Lifetime);
            if (!context.Disposed() && context.Api.Session == session) context.InvalidatePlaylist(playlist.Id);
            if (!Current()) return;
            Target = LibraryData.FromPlaylist(updated); LinkUri = PlaylistSharing.ShareUri(updated);
            AccessAction = ShareAccessAction.None; RefreshLink(); SetShareMessage(UiText.Get("share.link.updated"));
        }
        catch (Exception error)
        {
            if (!context.Disposed() && context.Api.Session == session) context.InvalidatePlaylist(playlist.Id);
            if (Current())
            {
                // The server may already have reset it. Never re-enable a stale link.
                RefreshLink();
                SetShareMessage(UiText.Compose($"{context.FriendlyError(error)}{UiText.Get("share.link.reopenHint")}"));
                AccessAction = ShareAccessAction.None;
            }
        }
        finally
        {
            SecretResetting = false;
            var completion = SecretResetCompletion; SecretResetCompletion = null; completion?.TrySetResult();
            if (!context.Disposed()) RefreshPrivateShare();
        }
    }
}
