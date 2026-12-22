using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ArtworkPresentation
{
    internal readonly ObservableValue<bool> HasAvatar = new(false);
    internal readonly ObservableValue<string> ProfileInitial = new("");

    internal CancellationTokenSource? AvatarLoading { get; private set; }

    private long avatarGeneration;
    internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, Task<PlayerPalette>> PlayerPalettes = new();
    internal CoverGlassBackdrop? CollectionGlass;
    internal CoverGlassBackdrop? UserHeaderGlass;

    private (PlayerPalette Palette, long Generation)? pendingPlayerPalette;
    internal Storage.FaviconLoader? DescriptionFavicons;

    internal Storage.FaviconLoader Favicons => DescriptionFavicons ??= new(Ui.Runtime.ImageDiskCache);

    internal Task<ImageSource?> LoadFaviconAsync(Uri uri, CancellationToken token) =>
        Favicons.LoadAsync(uri, token);

    internal void ScheduleCardGlass()
    {
        if (OperatingSystem.IsWindows() && Ui.Navigation.CurrentPage.Value == Page.Track && !Ui.PlayerControls.Expanded.Host.IsVisible) return;
        if (Ui.DialogsView.TrackDialogVisible) return;
        // Scroll layout changes which pooled rows are visible every frame. Let
        // their controls use the available artwork until the viewport settles.
        if (!Ui.PlayerControls.Expanded.Host.IsVisible && Ui.TrackScrollInMotion()) return;
        RefreshCardGlass();
    }

    private void RefreshCardGlass()
    {
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Window.WindowState == WindowState.Minimized) return;
        if (Ui.PlayerControls.Expanded.Host.IsVisible)
        {
            Ui.PlayerControls.Expanded.RefreshArtworkGlass();
            return;
        }
        if (!Ui.Identity.Workspace.IsVisible) return;

        // Preparing glass renders into a separate surface on the UI thread.
        // Spread captures across frames when a batch of covers arrives.
        if (Ui.Navigation.CurrentPage.Value == Page.Home && Ui.GetHomeMix().Carousel.PrepareGlass()) return;
        var hero = Ui.Navigation.CurrentPage.Value switch
        {
            Page.Track => Ui.GetTrackDetails().Glass,
            Page.UserProfile => UserHeaderGlass,
            Page.LibraryCollection => CollectionGlass,
            _ => null
        };
        if (hero != null)
        {
            if (Ui.Navigation.CurrentPage.Value != Page.UserProfile) hero.RefreshArtwork();
            if (hero.Prepare()) return;
        }
        // A scrollbar drag or precision wheel can move the viewport without
        // a running spring. Avoid synchronously reading back artwork for rows
        // that are about to leave the screen. ResumeLibraryPointer restarts it.
        if (OperatingSystem.IsWindows() && Ui.CollectionView.LibraryHoverSuspended) return;
        foreach (var row in Ui.RowState.LikedRows.Values)
            if (row.PrepareTrackArtGlass(Ui.ShellControls.ContentFrame.Bounds)) return;
    }

    internal void SetPlayerArtwork(ImageSource? source, long generation, bool pending = false)
    {
        if (generation != Ui.PlaybackState.PlayGeneration) return;
        var display = source != null ? (IImageSource)source : Icons.Source(Icons.MissingTrackArtwork);
        if (!pending || source != null || !Ui.PlayerControls.PlayerVisible.Value)
            SetMiniArtwork(display, generation);
        if (source != null || !pending || Ui.PlayerControls.Expanded.Artwork.Source == null)
            Ui.PlayerControls.Expanded.SetArtwork(display, generation);
        if (source == null)
        {
            // Keep the previous hue until the new cover is available. Fading to
            // neutral here would reverse the colour transition when it arrives.
            if (pending) return;
            SetPlayerPalette(PlayerPalette.Neutral, generation);
            return;
        }
        Ui.Runtime.Run(async () =>
        {
            var palette = await PlayerPalettes.GetValue(source, image => Task.Run(() =>
            {
                try { return PlayerPalette.FromArtwork(image); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
                { return PlayerPalette.Neutral; }
            }, Ui.Runtime.Lifetime.Token));
            if (!Ui.Runtime.IsDisposed && generation == Ui.PlaybackState.PlayGeneration && ReferenceEquals(Ui.PlayerControls.QueuedMiniArtwork?.Source ?? Ui.PlayerControls.Artwork.Source, source))
                SetPlayerPalette(palette, generation);
        });
    }

    private void SetPlayerPalette(PlayerPalette palette, long generation)
    {
        if (OperatingSystem.IsLinux() && Ui.CollectionView.LibraryHoverSuspended && Ui.TrackScrollInMotion()) pendingPlayerPalette = (palette, generation);
        else { pendingPlayerPalette = null; Ui.PlayerControls.Backdrop.SetPalette(palette); }
    }

    internal void ApplyPendingPlayerPalette()
    {
        if (pendingPlayerPalette is { } pending && pending.Generation == Ui.PlaybackState.PlayGeneration)
            Ui.PlayerControls.Backdrop.SetPalette(pending.Palette);
        pendingPlayerPalette = null;
    }

    internal void SetMiniArtwork(IImageSource source, long generation)
    {
        if (Ui.PlayerControls.MiniArtworkFade.ContentOpacity > 0)
        {
            Ui.PlayerControls.QueuedMiniArtwork = (source, generation);
            return;
        }
        Ui.PlayerControls.QueuedMiniArtwork = null;
        if (ReferenceEquals(Ui.PlayerControls.Artwork.Source, source)) return;
        if (Ui.PlayerControls.PlayerVisible.Value && Ui.Identity.Workspace.IsVisible && Ui.PlayerControls.Artwork.Source is { } previous)
            ArtworkTransition.Show(Ui.PlayerControls.MiniArtworkFade, Ui.PlayerControls.OutgoingMiniCover, Ui.PlayerControls.OutgoingMiniArtwork, previous, Color.FromRgb(59, 59, 59));
        Ui.PlayerControls.Artwork.Source = source;
    }

    internal void ResetMiniArtwork()
    {
        Ui.PlayerControls.QueuedMiniArtwork = null;
        Ui.PlayerControls.MiniArtworkFade.Transition = ContentTransition.CreateNone();
        Ui.PlayerControls.MiniArtworkFade.Content = Ui.PlayerControls.OutgoingMiniCover;
        Ui.PlayerControls.MiniArtworkFade.Content = null;
        Ui.PlayerControls.OutgoingMiniArtwork.Source = null;
        Ui.PlayerControls.Artwork.Source = Icons.Source(Icons.MissingTrackArtwork);
    }

    internal void ResetProfileAvatar()
    {
        ++avatarGeneration;
        AvatarLoading?.Cancel(); AvatarLoading?.Dispose(); AvatarLoading = null;
        HasAvatar.Value = false;
        ProfileInitial.Value = "";
        ProfileAvatar.Source = ProfileMenuAvatar.Source = null;
    }

    internal void UpdateProfileAvatar(SoundCloudUser user)
    {
        ResetProfileAvatar();
        ProfileInitial.Value = System.Globalization.StringInfo.GetNextTextElement(user.Username.Trim().Length > 0 ? user.Username.Trim() : "?").ToUpperInvariant();
        AvatarLoading = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        var token = AvatarLoading.Token;
        var generation = avatarGeneration;
        Ui.Runtime.Run(async () =>
        {
            var source = await Loader.FetchImageAsync(user.AvatarUrl, token);
            token.ThrowIfCancellationRequested();
            if (source == null || generation != avatarGeneration || Ui.Runtime.IsDisposed || Ui.Identity.User?.Id != user.Id) return;
            ProfileAvatar.Source = ProfileMenuAvatar.Source = source;
            HasAvatar.Value = true;
        });
    }

    // Cache metadata, pruning and the first pixel decode must not run in a row's
    // binding/render pass. Only publishing the prepared source returns to the UI.
    internal async Task LoadArtworkAsync(SoundCloudTrack track, long generation)
    {
        // Share the same full-size source as cards instead of fetching the API's
        // thumbnail URL into a separate player cache.
        var source = await Loader.GetLibraryArtworkAsync(track);
        if (generation == Ui.PlaybackState.PlayGeneration && !Ui.Runtime.IsDisposed)
        {
            if (source != null)
            {
                Loader.CoverCache[track.Id] = source;
            }
            SetPlayerArtwork(source ?? Loader.CoverCache.GetValueOrDefault(track.Id), generation);
        }
    }
}
