using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class PlayerPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        CollectionViewState CollectionView,
        PlaylistDialogState DialogsView,
        CanvasPresentation Canvas,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        SocialActions Social,
        PlaybackCoordinator Playback,
        TrackRows Rows,
        SearchPresentation Search,
        ProfilePresentation Profiles,
        PlaylistDialogs Dialogs,
        TrackPageHost Track,
        Action<string, Action> OpenExternalUrl,
        Action ToggleCompactQueue,
        Func<Platform.DisplayMetrics> GetDisplayMetrics);

    private readonly Dependencies Ui;

    internal PlayerPresentation(Dependencies dependencies) => Ui = dependencies;

    internal void ToggleMute()
    {
        if (Ui.PlayerControls.Volume.Value > 0) { Ui.PlayerControls.PreviousVolume = Ui.PlayerControls.Volume.Value; Ui.PlayerControls.Volume.Value = 0; }
        else Ui.PlayerControls.Volume.Value = Ui.PlayerControls.PreviousVolume > 0 ? Ui.PlayerControls.PreviousVolume : 70;
    }

    internal void InitializeLyrics()
    {
        Ui.PlayerControls.Lyrics = new(Ui.Runtime.DataPaths.Cache, Ui.Search.LyricSearch, new(
            Window: () => Ui.Runtime.Window!, Player: () => Ui.PlayerControls.Expanded, Settings: () => Ui.Options.Preferences,
            Disposed: () => Ui.Runtime.IsDisposed, AudioReady: () => Ui.PlaybackState.AudioReady,
            Playing: () => Ui.PlaybackState.IsPlaying.Value && !Ui.PlaybackState.Loading.Value,
            Seek: time => { Ui.PlayerControls.Progress.Value = Math.Clamp(time, 0, Ui.PlayerControls.Progress.Maximum); Ui.Playback.FlushSeek(); },
            Scrolls: Ui.Navigation.SmoothScrolls, Status: Ui.Navigation.Status, OpenExternal: Ui.OpenExternalUrl, Run: Ui.Runtime.Run, Lifetime: Ui.Runtime.Lifetime.Token));
    }

    internal void InitializeTimeline()
    {
        var slider = ThinSlider().Minimum(0).Maximum(1).Value(0).OnValueChanged(Ui.Playback.QueueSeek)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) Ui.Playback.BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) Ui.Playback.EndSeekDrag(); });
        Ui.PlayerControls.Timeline = new(slider, Ui.PlayerControls.CurrentTime, Ui.PlayerControls.TotalTime,
            () => !Ui.Runtime.IsDisposed && Ui.PlaybackState.AudioReady && !Ui.PlaybackState.Paused && !Ui.Playback.SeekDragging && !Ui.Playback.Seeking && Ui.Playback.PendingSeek == null,
            () => Ui.CollectionView.LibraryHoverSuspended ? Ui.Runtime.Window?.DpiScale ?? 0 : 0);
    }

    internal void InitializeArtwork()
    {
        Ui.PlayerControls.Artwork = Icons.View("music-notes", 48).StretchMode(Stretch.UniformToFill);
    }

    internal void ReleaseExpandedPlayer()
    {
        Ui.PlayerControls.Expanded.Dispose();
        HiddenPlayerWarmup?.Dispose();
    }

    internal void DisposeTimeline()
    {
        Ui.PlayerControls.Timeline.Dispose();
        foreach (var hover in Ui.PlayerControls.HoverReveals) hover.Dispose();
    }
}
