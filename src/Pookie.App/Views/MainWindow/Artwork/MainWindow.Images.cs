using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly ObservableValue<bool> hasAvatar = new(false);
    private readonly ObservableValue<string> profileInitial = new("");
    private CancellationTokenSource? avatarLoading;
    private long avatarGeneration;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, Task<PlayerPalette>> playerPalettes = new();
    private CoverGlassBackdrop? collectionGlass, userHeaderGlass;
    private (PlayerPalette Palette, long Generation)? pendingPlayerPalette;
    private Storage.FaviconLoader? descriptionFavicons;

    private static CoverGlassBackdrop AttachCardGlass(TrackPageColumns card, Image artwork, bool deferRefraction = false)
    {
        var backdrop = new CoverGlassBackdrop(artwork, card, deferRefraction: deferRefraction);
        VisualTree.Visit(card, element =>
        {
            if (element is MaterialTrackButton button) button.AttachGlassBackdrop(backdrop);
            if (element is ExpandedGlassSurface surface) surface.SetBackdrop(backdrop);
        });
        return backdrop;
    }

    private void ScheduleCardGlass()
    {
        if (OperatingSystem.IsWindows() && page.Value == Page.Track && !fullPlayer.Host.IsVisible) return;
        if (TrackDialogVisible) return;
        // Scroll layout changes which pooled rows are visible every frame. Let
        // their controls use the available artwork until the viewport settles.
        if (!fullPlayer.Host.IsVisible && TrackScrollInMotion()) return;
        RefreshCardGlass();
    }

    private void RefreshCardGlass()
    {
        if (disposed || Window.WindowState == WindowState.Minimized) return;
        if (fullPlayer.Host.IsVisible)
        {
            fullPlayer.RefreshArtworkGlass();
            return;
        }
        if (!workspace.IsVisible) return;

        // Preparing glass renders into a separate surface on the UI thread.
        // Spread captures across frames when a batch of covers arrives.
        if (page.Value == Page.Home && homeMix.Carousel.PrepareGlass()) return;
        var hero = page.Value switch
        {
            Page.Track => trackDetails.Glass,
            Page.UserProfile => userHeaderGlass,
            Page.LibraryCollection => collectionGlass,
            _ => null
        };
        if (hero != null)
        {
            if (page.Value != Page.UserProfile) hero.RefreshArtwork();
            if (hero.Prepare()) return;
        }
        // A scrollbar drag or precision wheel can move the viewport without
        // a running spring. Avoid synchronously reading back artwork for rows
        // that are about to leave the screen. ResumeLibraryPointer restarts it.
        if (OperatingSystem.IsWindows() && libraryHoverSuspended) return;
        foreach (var row in likedRows.Values)
            if (row.PrepareTrackArtGlass(contentFrame.Bounds)) return;
    }

    private void SetPlayerArtwork(ImageSource? source, long generation, bool pending = false)
    {
        if (generation != playGeneration) return;
        var display = source != null ? (IImageSource)source : Icons.Source(Icons.MissingTrackArtwork);
        if (!pending || source != null || !playerVisible.Value)
            SetMiniArtwork(display, generation);
        if (source != null || !pending || fullPlayer.Artwork.Source == null)
            fullPlayer.SetArtwork(display, generation);
        if (source == null)
        {
            // Keep the previous hue until the new cover is available. Fading to
            // neutral here would reverse the colour transition when it arrives.
            if (pending) return;
            SetPlayerPalette(PlayerPalette.Neutral, generation);
            return;
        }
        Run(async () =>
        {
            var palette = await playerPalettes.GetValue(source, image => Task.Run(() =>
            {
                try { return PlayerPalette.FromArtwork(image); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
                { return PlayerPalette.Neutral; }
            }, lifetime.Token));
            if (!disposed && generation == playGeneration && ReferenceEquals(queuedMiniArtwork?.Source ?? artwork.Source, source))
                SetPlayerPalette(palette, generation);
        });
    }

    private void SetPlayerPalette(PlayerPalette palette, long generation)
    {
        if (OperatingSystem.IsLinux() && libraryHoverSuspended && TrackScrollInMotion()) pendingPlayerPalette = (palette, generation);
        else { pendingPlayerPalette = null; playerBackdrop.SetPalette(palette); }
    }

    private void ApplyPendingPlayerPalette()
    {
        if (pendingPlayerPalette is { } pending && pending.Generation == playGeneration)
            playerBackdrop.SetPalette(pending.Palette);
        pendingPlayerPalette = null;
    }

    private void SetMiniArtwork(IImageSource source, long generation)
    {
        if (miniArtworkFade.ContentOpacity > 0)
        {
            queuedMiniArtwork = (source, generation);
            return;
        }
        queuedMiniArtwork = null;
        if (ReferenceEquals(artwork.Source, source)) return;
        if (playerVisible.Value && workspace.IsVisible && artwork.Source is { } previous)
            ArtworkTransition.Show(miniArtworkFade, outgoingMiniCover, outgoingMiniArtwork, previous, Color.FromRgb(59, 59, 59));
        artwork.Source = source;
    }

    private void ResetMiniArtwork()
    {
        queuedMiniArtwork = null;
        miniArtworkFade.Transition = ContentTransition.CreateNone();
        miniArtworkFade.Content = outgoingMiniCover;
        miniArtworkFade.Content = null;
        outgoingMiniArtwork.Source = null;
        artwork.Source = Icons.Source(Icons.MissingTrackArtwork);
    }

    private void ResetProfileAvatar()
    {
        ++avatarGeneration;
        avatarLoading?.Cancel(); avatarLoading?.Dispose(); avatarLoading = null;
        hasAvatar.Value = false;
        profileInitial.Value = "";
        profileAvatar.Source = profileMenuAvatar.Source = null;
    }

    private void UpdateProfileAvatar(SoundCloudUser user)
    {
        ResetProfileAvatar();
        profileInitial.Value = System.Globalization.StringInfo.GetNextTextElement(user.Username.Trim().Length > 0 ? user.Username.Trim() : "?").ToUpperInvariant();
        avatarLoading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = avatarLoading.Token;
        var generation = avatarGeneration;
        Run(async () =>
        {
            var source = await artworkLoader.FetchImageAsync(user.AvatarUrl, token);
            token.ThrowIfCancellationRequested();
            if (source == null || generation != avatarGeneration || disposed || me?.Id != user.Id) return;
            profileAvatar.Source = profileMenuAvatar.Source = source;
            hasAvatar.Value = true;
        });
    }

    // Cache metadata, pruning and the first pixel decode must not run in a row's
    // binding/render pass. Only publishing the prepared source returns to the UI.
    private async Task LoadArtworkAsync(SoundCloudTrack track, long generation)
    {
        // Share the same full-size source as cards instead of fetching the API's
        // thumbnail URL into a separate player cache.
        var source = await artworkLoader.GetLibraryArtworkAsync(track);
        if (generation == playGeneration && !disposed)
        {
            if (source != null)
            {
                artworkLoader.CoverCache[track.Id] = source;
            }
            SetPlayerArtwork(source ?? artworkLoader.CoverCache.GetValueOrDefault(track.Id), generation);
        }
    }
}
