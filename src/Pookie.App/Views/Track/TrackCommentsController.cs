using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record TrackCommentBindings(
    Func<TrackDetailState?> Read,
    Action<TrackDetailState?> Publish,
    Func<long, long, bool> IsCurrent,
    Action RenderHeader,
    Func<CancellationToken, Task> WaitForPaint,
    Func<ScrollViewer> Scroll,
    Action<Image, string?, long, Action?> LoadAvatar,
    Action<string?> OpenLink,
    Action<UIElement, Func<SoundCloudUser?>> UserLink,
    Action<long, SoundCloudTrack, SoundCloudComment, bool> UpdateProfile);

/// <summary>Owns comment pagination, drafts, writes, replies and waveform previews for the current track.</summary>
internal sealed partial class TrackCommentsController(TrackPageContext app, TrackPagePlayback audio,
    TrackPageShell shell, TrackCommentBindings ui) : IDisposable
{
    private TrackDetailState? State { get => ui.Read(); set => ui.Publish(value); }
    private TrackWaveform waveform = null!;
    internal TextBlock Title = null!, Status = null!;
    internal StackPanel Rows = null!;
    internal LibraryLoadingView Loading = null!;
    internal Button More = null!;
    internal bool HasPendingRows => stagedCommentRows != null;
    private long renderedCommentsTrack;
    private double renderedCommentsDuration;
    private long renderedCommentsViewer;
    private SoundCloudComment[] renderedComments = [];
    internal int CommentCount => renderedComments.Length;
    private int renderedCommentCount;
    private SoundCloudComment[]? stagedCommentRows;
    private TaskCompletionSource? stagedCommentsReady;

    internal Grid BuildWaveformLayer(TrackWaveform trackWaveform)
    {
        waveform = trackWaveform;
        MarkerLayer = new CommentMarkerLayer();
        MarkerLayer.Columns("*").Rows("*").Top().Height(24).Margin(0, 103, 0, 0);
        WaveCommentPreview = new WaveCommentPreview();
        CommentPreviewTimer = new DispatcherTimer(TimeSpan.FromSeconds(4));
        CommentPreviewTimer.Tick += () => { CommentPreviewTimer.Stop(); AutoComment = null; RefreshTrackCommentPreview(); };
        WaveformLayer = new ViewportGrid().Columns("*").Rows("*").Height(146).Children(waveform, MarkerLayer, WaveCommentPreview);
        WaveformLayer.SizeChanged += _ => PositionTrackCommentMarkers();
        return WaveformLayer;
    }

    internal TrackCommentActionRow BuildActions(FrameworkElement leading, FrameworkElement trailing) =>
        Actions = new(leading, TrackCommentComposerView(), trailing);

    internal FrameworkElement BuildHeader()
    {
        Title = new TextBlock().FontSize(21).Bold();
        Status = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        Rows = new ViewportStackPanel { Viewport = () => ui.Scroll().Bounds }.Vertical().Spacing(26);
        Loading = new LibraryLoadingView(Rows, preview: true);
        Loading.Skeleton.CommentRows = true;
        Loading.Skeleton.PreviewItems = 3;
        Loading.Skeleton.SetGeometry(0, 1, false);
        More = TrackButtons.Action(new TextBlock().Text(UiText.Get("comments.loadMore")).FontSize(14).SemiBold()
            .Foreground(TrackButtons.OnSurface), () => app.Run(MoreAsync), TrackButtons.Text).Left();
        return new Grid().Columns("*,Auto").Rows("Auto").Spacing(12)
            .Children(Title.Column(0).CenterVertical(), TrackCommentSortView().Column(1));
    }

    internal void Deactivate()
    {
        ResetPreview();
        Loading.Skeleton.SetActive(false);
    }

    internal void RefreshVisibility()
    {
        Loading.Skeleton.SetActive(app.Page.Value == Page.Track && Loading.Loading);
        if (app.Page.Value != Page.Track) ResetPreview();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        FinishStagedComments();
        ResetPreview();
        CommentPreviewTimer.Dispose();
        Loading.Dispose();
    }
}
