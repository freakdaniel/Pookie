using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class PlaylistDialogs
{
    internal readonly ObservableValue<bool> PlaylistPickerOpen = new(false);

    internal StackPanel PlaylistChoices { get; private set; } = null!;

    internal TextBlock PlaylistPickerTrack { get; private set; } = null!;
    internal TextBlock PlaylistPickerMessage { get; private set; } = null!;

    internal TextBlock PlaylistPickerArtist { get; private set; } = null!;

    internal TextBlock PlaylistPickerDuration { get; private set; } = null!;
    internal TextBlock PlaylistPickerPlays { get; private set; } = null!;
    private Image playlistPickerCover = null!;

    internal PaletteGlassCard PlaylistPickerPreview { get; private set; } = null!;

    internal PlaylistDialogContent PlaylistDialogContent { get; private set; } = null!;

    internal Button PlaylistPickerClose { get; private set; } = null!;

    internal Button PlaylistPickerCreate { get; private set; } = null!;
    private Button playlistPickerAdd = null!;
    private Border playlistPickerFocus = null!;
    private readonly ObservableValue<bool> playlistPickerSection = new(false);

    internal PlaylistDialogPages PlaylistDialogPages { get; private set; } = null!;

    internal LibraryLoadingView PlaylistPickerLoading { get; private set; } = null!;

    internal bool PlaylistPickerClosing { get; private set; }

    private bool playlistResultAwaitingEntrance;

    internal SoundCloudTrack? PlaylistPickerTarget { get; private set; }

    private CancellationTokenSource? playlistPickerRequest;
    private long playlistPickerGeneration;
    internal readonly HashSet<(WebSession Session, long Playlist, long Track)> PendingPlaylistAdds = [];
    private readonly HashSet<long> playlistPickerIds = [];

    internal Button AddToPlaylistButton(Func<SoundCloudTrack?> track, string style = TrackButtons.Tonal, double size = 40) =>
        TrackButtons.Icon(Icons.View("playlist-plus", 20, TrackButtons.OnSurface),
            () => { if (track() is { } item) Ui.Runtime.Run(() => OpenPlaylistPickerAsync(item)); }, style, size).Hint(UiText.Get("playlist.actions.addTrack"));

    internal FrameworkElement PlaylistPickerView()
    {
        PlaylistChoices = new StackPanel().Vertical().Spacing(8);
        PlaylistPickerTrack = new TextBlock().FontSize(15).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        PlaylistPickerArtist = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis);
        playlistPickerCover = new Image().Width(56).Height(56).StretchMode(Stretch.UniformToFill);
        PlaylistPickerDuration = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).Right();
        PlaylistPickerPlays = new TextBlock().FontSize(12).Foreground(ShellAppearance.Muted).Right();
        PlaylistPickerPreview = TrackDialogChrome.Preview(Ui.Artwork.Covers.ArtworkLayer(playlistPickerCover), PlaylistPickerTrack, PlaylistPickerArtist,
            new StackPanel().Vertical().Spacing(5).Children(PlaylistPickerDuration, CompactTrackRow.CreatePlayCountLine(PlaylistPickerPlays, 12, ShellAppearance.MutedIcon)));
        PlaylistPickerMessage = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).MaxHeight(40).Margin(24, 0, 24, 0).IsVisible(false);
        var scroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .Content(PlaylistChoices);
        PlaylistPickerLoading = Ui.Library.CreateLibraryLoadingView(scroll);
        PlaylistPickerLoading.Skeleton.PlaylistRows = true;
        PlaylistPickerLoading.Root.ClipToBounds = true;
        PlaylistPickerLoading.Root.Margin = new Thickness(16, 0, 8, 20);
        PlaylistPickerClose = TrackButtons.Icon(Icons.View("x", 20), ClosePlaylistPicker, TrackButtons.Glass).Top();
        ((MaterialTrackButton)PlaylistPickerClose).UseLightGlassFinish();
        playlistPickerAdd = SectionTabs.Create(UiText.Get("common.add"), playlistPickerSection, false, () => ShowPlaylistCreation(false), animateSelection: false);
        PlaylistPickerCreate = SectionTabs.Create(UiText.Get("common.create"), playlistPickerSection, true, () => ShowPlaylistCreation(true), animateSelection: false);
        playlistPickerFocus = new Border { Focusable = true, IsTabStop = false }.Height(32).Margin(24, 24, 24, 0)
            .Background(Color.Transparent).BorderThickness(0).Child(new StackPanel().Horizontal().Spacing(24).Children(playlistPickerAdd, PlaylistPickerCreate));
        var list = new DockPanel().LastChildFill().Spacing(12).Children(
            PlaylistPickerMessage.DockTop(), PlaylistPickerLoading.Root);
        PlaylistDialogPages = new PlaylistDialogPages(list, PlaylistCreationView());
        var pages = new DockPanel().LastChildFill().Spacing(16).Children(playlistPickerFocus.DockTop(), PlaylistDialogPages);
        var card = TrackDialogChrome.MatteBody(pages, () => PlaylistDialogContent?.Resizing == true)
            .MaxHeight(PlaylistDialogContent.MaximumBodyHeight);
        PlaylistDialogContent = new PlaylistDialogContent(card, PlaylistPickerPreview);
        Ui.DialogsView.PlaylistDialog = TrackDialogChrome.MatteDialog(PlaylistDialogContent, card, playlistPickerFocus, PlaylistPickerClose,
            () => PlaylistDialogPages.Animating, reserveTransitionHeight: true);
        Ui.DialogsView.PlaylistDialog.DismissRequested = ClosePlaylistPicker;
        Ui.DialogsView.PlaylistDialog.Opened = () =>
        {
            if (playlistResultAwaitingEntrance) PresentPlaylistChoices();
            PlaylistDialogContent.RevealTrack();
        };
        Ui.DialogsView.PlaylistDialog.Closed = () =>
        {
            UpdatePageCacheForOverlay();
            PlaylistPickerClosing = false;
            PlaylistDialogContent.FreezeSize();
            PlaylistDialogContent.ResetTrack(); PlaylistPickerPreview.ResetPalette();
            Ui.Artwork.Covers.StopCardArtwork(playlistPickerCover); playlistPickerCover.Source = null;
        };
        return Ui.DialogsView.PlaylistDialog;
    }

    internal async Task WarmPlaylistDialogAsync()
    {
        PlaylistDialogContent.ShowTrackImmediately();
        try
        {
            PlaylistDialogPages.Show(true, animate: false);
            FitPlaylistCreation(); Ui.DialogsView.PlaylistDialog.InvalidateTransitionSnapshot();
            await Ui.DialogsView.PlaylistDialog.WarmTransitionAsync(Ui.Runtime.Lifetime.Token);
            PlaylistDialogPages.Show(false, animate: false);
            PlaylistDialogPages.ListHeight = PlaylistDialogContent.PreferredBodyHeight;
            PlaylistDialogContent.SetLoadingSize(false);
            PlaylistPickerLoading.Skeleton.IsVisible = true;
            Ui.DialogsView.PlaylistDialog.InvalidateTransitionSnapshot();
            await Ui.DialogsView.PlaylistDialog.WarmTransitionAsync(Ui.Runtime.Lifetime.Token);
        }
        finally
        {
            PlaylistPickerLoading.Skeleton.IsVisible = false;
            PlaylistDialogPages.Show(false, animate: false);
            PlaylistDialogContent.SetLoadingSize(false);
            PlaylistDialogContent.ResetTrack(); Ui.DialogsView.PlaylistDialog.InvalidateTransitionSnapshot();
        }
        await Ui.DialogsView.PlaylistDialog.WarmTransitionAsync(Ui.Runtime.Lifetime.Token);
    }

    internal void ClosePlaylistPicker()
    {
        if (PlaylistPickerClosing && !Ui.Runtime.IsDisposed) return;
        PlaylistPickerOpen.Value = false;
        PlaylistDialogContent.FreezeSize();
        ResetPlaylistPickerRequest();
        if (Ui.Runtime.IsDisposed) { Ui.DialogsView.PlaylistDialog?.Close(immediate: true); return; }
        if (Ui.DialogsView.PlaylistDialog?.IsOpen != true) return;
        PlaylistPickerClosing = true;
        PlaylistDialogContent.IsHitTestVisible = false;
        PlaylistDialogContent.HideTrack(() =>
        {
            PlaylistPickerClosing = false;
            Ui.DialogsView.PlaylistDialog.Close();
        });
    }

    private void SetPlaylistPickerMessage(string text)
    { PlaylistPickerMessage.Text = text; PlaylistPickerMessage.IsVisible = text.Length > 0; }

    private void ResetPlaylistPickerRequest()
    {
        ++playlistPickerGeneration;
        playlistPickerRequest?.Cancel(); playlistPickerRequest?.Dispose(); playlistPickerRequest = null;
        playlistResultAwaitingEntrance = false;
        PlaylistPickerLoading.SetLoading(false); PlaylistPickerTarget = null;
    }

    internal async Task OpenPlaylistPickerAsync(SoundCloudTrack track)
    {
        ResetPlaylistPickerRequest();
        var generation = playlistPickerGeneration;
        var alreadyOpen = Ui.DialogsView.PlaylistDialog.IsOpen;
        var reversingTrack = PlaylistPickerClosing;
        PlaylistPickerClosing = false; PlaylistDialogContent.IsHitTestVisible = true;
        if (!reversingTrack) PlaylistDialogContent.ResetTrack();
        if (!reversingTrack) PlaylistPickerPreview.ResetPalette();
        PlaylistDialogContent.SetLoadingSize(Ui.DialogsView.PlaylistDialog.IsVisible);
        PlaylistDialogPages.ListHeight = PlaylistDialogContent.PreferredBodyHeight;
        ResetPlaylistCreation();
        PlaylistPickerTarget = track; PlaylistPickerOpen.Value = true;
        PlaylistPickerTrack.Text = track.Title; PlaylistPickerArtist.Text = track.Author;
        PlaylistPickerDuration.Text = TrackText.FormatTime(track.DurationSeconds);
        PlaylistPickerPlays.Text = track.PlaybackCount is { } plays ? TrackText.ShortCount(plays) : "—";
        PlaylistChoices.Clear(); playlistPickerIds.Clear(); SetPlaylistPickerMessage("");
        var artwork = track.ArtworkUrl ?? track.User?.AvatarUrl;
        Ui.Artwork.Covers.SetCardArtwork(playlistPickerCover, null, artwork);
        playlistPickerRequest = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        var token = playlistPickerRequest.Token;
        Ui.DialogsView.PlaylistDialog.InvalidateTransitionSnapshot();
        Ui.DialogsView.PlaylistDialog.Show();
        UpdatePageCacheForOverlay();
        if (alreadyOpen) PlaylistDialogContent.RevealTrack();
        Ui.Runtime.Run(() => LoadPlaylistPickerArtworkAsync(artwork, generation, token));
        if (Ui.Runtime.Demo || Ui.Identity.User is not { } user || Ui.Runtime.Api.Session is not { } session)
        { SetPlaylistPickerMessage(UiText.Get("auth.required.ownPlaylist")); PresentPlaylistChoices(); return; }
        PlaylistPickerLoading.SetLoading(true);
        try
        {
            // A cached response can deserialize and validate playlist membership
            // synchronously. Keep that work out of the dialog's opening input turn.
            var playlists = await Task.Run(() => Ui.Runtime.Api.GetPlaylistChoicesForTrackAsync(user.Id, track.Id, token), token);
            if (Ui.Runtime.IsDisposed || generation != playlistPickerGeneration || Ui.Runtime.Api.Session != session) return;
            SetPlaylistPickerMessage(playlists.Length == 0 ? UiText.Get("playlist.picker.createFirst") : "");
            foreach (var item in playlists)
                if (playlistPickerIds.Add(item.Playlist!.Id)) PlaylistChoices.Add(PlaylistChoice(item, user.Id, track, session, generation));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        { if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration) SetPlaylistPickerMessage(WindowFeedback.FriendlyError(error)); }
        finally
        {
            if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration)
                PresentPlaylistChoices();
        }
    }

    private void PresentPlaylistChoices()
    {
        // A changing body during perspective requires a fresh card capture
        // and blur at every height. Resize the live card after the handoff.
        playlistResultAwaitingEntrance = Ui.DialogsView.PlaylistDialog.IsOpening;
        if (playlistResultAwaitingEntrance) return;
        FitPlaylistList();
        PlaylistPickerLoading.SetLoading(false);
    }

    private void FitPlaylistList()
    {
        PlaylistDialogPages.ListHeight = PlaylistDialogContent.PlaylistHeight(PlaylistChoices.Count, PlaylistPickerMessage.IsVisible);
        PlaylistDialogPages.InvalidateMeasure();
        if (!PlaylistDialogPages.Creating) PlaylistDialogContent.FitPlaylists(PlaylistChoices.Count, PlaylistPickerMessage.IsVisible);
        Ui.DialogsView.PlaylistDialog.InvalidateTransitionSnapshot();
    }

    private Button PlaylistChoice(LibraryItem item, long userId, SoundCloudTrack track, WebSession session, long generation, bool confirmed = false)
    {
        var playlist = item.Playlist!;
        var cover = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
        Ui.Artwork.Covers.SetCollectionArtwork(cover, item);
        Button button = null!;
        var title = new DockPanel().LastChildFill().Spacing(6).Children(
            Icons.View("lock-simple", 14, ShellAppearance.MutedIcon).DockRight().CenterVertical().IsVisible(playlist.Sharing == "private"),
            new TextBlock().Text(item.Title).FontSize(14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis));
        title.HorizontalAlignment = HorizontalAlignment.Left;
        button = TrackButtons.Action(new Grid().Columns("44,*").Rows("Auto").Spacing(12).Children(
            new Border().CornerRadius(6).ClipToBounds().Child(Ui.Artwork.Covers.ArtworkLayer(cover)).Column(0),
            new StackPanel().Vertical().Spacing(4).Column(1).CenterVertical().Children(title,
                new TextBlock().Text(UiText.TrackCount(playlist.TrackCount)).FontSize(12).Foreground(ShellAppearance.Muted))),
            () => Ui.Runtime.Run(() => AddPickerTrackAsync(userId, playlist.Id, track, session, generation, button)), TrackButtons.Text, 64);
        button.CornerRadius = 10; button.Padding = new Thickness(8, 0);
        ((MaterialTrackButton)button).UseListStateLayer();
        ((FrameworkElement)button.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        if (confirmed || playlist.Tracks.Any(item => item.Id == track.Id)) TrackButtons.SetAvailability(button, false, false);
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
            if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration) Ui.Artwork.Covers.SetCollectionArtwork(cover, item, source, finished: true);
        });
        return button;
    }

    private async Task LoadPlaylistPickerArtworkAsync(string? url, long generation, CancellationToken token)
    {
        var image = await Ui.Artwork.Loader.FetchImageAsync(url, token, maximumSide: 256);
        if (Ui.Runtime.IsDisposed || generation != playlistPickerGeneration || !Ui.DialogsView.PlaylistDialog.IsOpen) return;
        Ui.Artwork.Covers.SetCardArtwork(playlistPickerCover, image, url, finished: true);
        if (image == null) return;
        var palette = await Ui.Artwork.PlayerPalettes.GetValue(image, source => Task.Run(() => PlayerPalette.FromArtwork(source), Ui.Runtime.Lifetime.Token));
        if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration && Ui.DialogsView.PlaylistDialog.IsOpen) PlaylistPickerPreview.SetPalette(palette);
    }

    private async Task AddPickerTrackAsync(long userId, long playlistId, SoundCloudTrack track, WebSession session, long generation, Button button)
    {
        if (Ui.Runtime.Api.Session != session || !PendingPlaylistAdds.Add((session, playlistId, track.Id))) return;
        TrackButtons.SetAvailability(button, false, true);
        var succeeded = false;
        try
        {
            await Ui.Runtime.Api.AddToPlaylistAsync(userId, playlistId, track.Id, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.Api.Session != session || Ui.Runtime.IsDisposed) return;
            succeeded = true;
            InvalidatePlaylistLibrary(playlistId);
            Ui.Navigation.Status.Value = UiText.Get("playlist.status.trackAdded");
        }
        catch (OperationCanceledException) when (Ui.Runtime.Lifetime.IsCancellationRequested) { return; }
        catch
        {
            if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration && Ui.Runtime.Api.Session == session)
                Ui.Navigation.Status.Value = UiText.Get("playlist.addTrack.failed");
        }
        finally
        {
            PendingPlaylistAdds.Remove((session, playlistId, track.Id));
            if (!Ui.Runtime.IsDisposed && generation == playlistPickerGeneration)
            {
                TrackButtons.SetAvailability(button, !succeeded, false);
                if (succeeded) button.Opacity = 1;
            }
        }
    }
}
