using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class QueuePresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        SearchPageState SearchState,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        CollectionViewState CollectionView,
        LibraryControls LibraryView,
        CanvasPresentation Canvas,
        Func<SoundCloudTrack, bool> AllowsRecommendation,
        Action CancelSeek,
        Action FlushSeek,
        PlayHandler PlayAsync,
        Func<Task> ToggleAsync,
        UpdateSystemMediaAction UpdateSystemMedia,
        Action RefreshLikedPlayback,
        BindCompactTrackRowAction BindCompactTrackRow,
        CreateCompactTrackRowAction CreateCompactTrackRow,
        Func<string> GetSearchPlaybackKey,
        SetChartQueueAction SetChartQueue,
        Func<bool> TrackScrollInMotion);

    private readonly Dependencies Ui;

    internal QueuePresentation(Dependencies dependencies)
    {
        Ui = dependencies;
        State = new(hasGoPlus: () => Ui.Identity.User?.HasGoPlus == true);
    }

    internal ItemsControl QueueList { get; private set; } = null!;
    internal readonly ObservableValue<bool> QueueOpen = new(false);
    internal readonly ObservableValue<bool> Shuffle = new(false);
    internal readonly ObservableValue<string> QueueStatus = new(UiText.Get("queue.empty.prompt"));

    internal FrameworkElement QueuePanel()
    {
        var close = TrackButtons.Icon(Icons.View("caret-down", 20, PlayerAppearance.SecondaryText), () => QueueOpen.Value = false, TrackButtons.Text, 32);
        var heading = new Grid().Columns("*,32").Rows("*").Spacing(12).Margin(24, 4, 20, 8).DockTop().Children(
            new StackPanel().Vertical().Spacing(5).CenterVertical().Column(0).Children(
                new TextBlock().Text(UiText.Get("header.queue")).FontSize(20).SemiBold(),
                new TextBlock().BindText(QueueStatus).Foreground(PlayerAppearance.SecondaryText).FontSize(12)
                    .TextTrimming(TextTrimming.CharacterEllipsis)), close.CenterVertical().Column(1));
        var card = new Border().Background(Color.Transparent).BorderThickness(0).Padding(0, 16, 0, 12)
            .Child(new DockPanel().LastChildFill().Spacing(4).Children(heading, QueueList));
        var drawer = new PlayerQueueDrawer(Ui.ShellControls.QueueButton, Ui.ShellControls.PlayerChrome, Ui.ShellControls.PlayerContentFrame, Ui.PlayerControls.Backdrop, card);
        QueueOpen.Changed += () => { if (QueueOpen.Value && QueuePresentationPending) RefreshQueue(); };
        Ui.ShellControls.Menus.Register(Ui.ShellControls.QueueButton, drawer, QueueOpen);
        return drawer;
    }

    internal void InitializeList()
    {
        QueueList = CreatePlaybackQueueList();
    }
}
