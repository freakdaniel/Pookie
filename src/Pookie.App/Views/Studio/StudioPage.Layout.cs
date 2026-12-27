using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class StudioPage
{
    internal StudioTrackSearch Search { get; private set; } = null!;
    internal ItemsControl List { get; private set; } = null!;
    private TextBlock plays = null!, reposts = null!, likes = null!, comments = null!, status = null!;
    private static readonly int[] StatColumns = [136, 116, 122, 110, 116];
    private static readonly string Columns = "*," + string.Join(",", StatColumns);
    internal LibraryLoadingView TrackLoading { get; private set; } = null!;

    internal Grid Build(LibraryPresentation library)
    {
        status = new TextBlock().FontSize(15).Foreground(ShellAppearance.Muted).CenterHorizontal().Margin(0, 24).IsVisible(false);
        var metrics = new Grid().Columns("*,*,*,*").Rows("Auto").Spacing(12).Children(
            Metric("headphones", "studio.plays", "PLAYS", out plays),
            Metric("megaphone", "profile.reposts.title", "REPOSTS", out reposts).Column(1),
            Metric("heart", "library.likes", "LIKES", out likes).Column(2),
            Metric("chat-pencil", "track.comments.heading", "COMMENTS", out comments).Column(3));
        MetricsLoading = library.CreateLibraryLoadingView(metrics);
        MetricsLoading.Skeleton.DrawPlaceholder = DrawMetrics;
        HeaderLoading = library.CreateLibraryLoadingView(TableHeader());
        HeaderLoading.Skeleton.DrawPlaceholder = DrawHeader;
        List = CreateList();
        TrackLoading = library.CreateLibraryLoadingView(new DockPanel().LastChildFill().Children(status.DockTop(), List));
        MetricsLoading.FadeInSkeleton = HeaderLoading.FadeInSkeleton = TrackLoading.FadeInSkeleton = true;
        MetricsLoading.Skeleton.Translucent = HeaderLoading.Skeleton.Translucent = true;
        TrackLoading.Skeleton.StatColumns = StatColumns;
        dashboard = new DockPanel().LastChildFill().Spacing(8).Children(
            new StackPanel().Vertical().Spacing(20).DockTop().Children(MetricsLoading.Root, HeaderLoading.Root), TrackLoading.Root);
        editor = new ContentControl().Background(Color.Transparent).BorderThickness(0).Padding(0).IsVisible(false);
        return new Grid().Children(dashboard, editor);
    }

    private Button Metric(string icon, string label, string metric, out TextBlock value)
    {
        value = new TextBlock().FontSize(24).Bold();
        var content = new Grid().Columns("Auto,*").Rows("Auto").Spacing(10).Children(
            new Image().Source(ImageSource.FromResource<StudioPage>($"Pookie.App.Assets.Stickle.{icon}.png"))
                .Width(48).Height(48).StretchMode(Stretch.Uniform).CenterVertical(),
            new StackPanel().Vertical().Spacing(3).CenterVertical().Column(1).Children(value,
                new TextBlock().Text(UiText.Get(label)).FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap)));
        var button = TrackButtons.Action(content, () =>
            openExternal("https://soundcloud.com/you/insights?timewindow=ALL_TIME&resolution=YEAR&scMetric=" + metric,
                () => navigation.Status.Value = UiText.Get("links.system.openFailed")), height: 88).CornerRadius(16).Padding(12, 0);
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private void ShowTotals(ArtistInsights? current, ArtistInsights? previous = null)
    {
        SetCount(plays, previous?.Plays, current?.Plays);
        SetCount(reposts, previous?.Reposts, current?.Reposts);
        SetCount(likes, previous?.Likes, current?.Likes);
        SetCount(comments, previous?.Comments, current?.Comments);
    }

    internal static string FormatQuota(UploadQuota? quota) => quota switch
    {
        { UnlimitedDuration: true } => "∞",
        { UploadSecondsLeft: int seconds } => TrackText.FormatTime(Math.Max(0, seconds)),
        _ => "—"
    };

    private void SetStatus(string message)
    {
        status.Text = message;
        status.IsVisible = message.Length > 0;
    }

    private Grid TableHeader()
    {
        static TextBlock Label(string key, int index) =>
            new TextBlock().Text(UiText.Get(key)).FontSize(13).SemiBold().Foreground(TrackButtons.OnSurface)
                .CenterHorizontal().CenterVertical().Column(index);
        Search = new StudioTrackSearch(UploadActions(), () => QuotaPopup.Close(restoreFocus: false), FilterChanged);
        return new Grid().Columns(Columns).Rows("Auto").Children(
            Search.Left().Margin(0, 0, 12, 0),
            new GlassCard { HoverEnabled = false, CacheShadow = OperatingSystem.IsLinux() }
                .Background(ShellHeader.GlassTint).Height(36).CornerRadius(18).IsHitTestVisible(false).Column(1).ColumnSpan(5),
            Label("studio.plays", 1), Label("library.likes", 2), Label("profile.reposts.title", 3),
            Label("track.comments.heading", 4), Label("studio.visibility", 5));
    }

    private static readonly string[] RowLabels = ["title", "author", "duration", "plays", "likes", "reposts", "comments", "sharing"];

    private static string Visibility(string? sharing) => sharing switch
    {
        "private" => UiText.Get("privacy.private"), "public" => UiText.Get("privacy.public"), _ => "—"
    };

    private ItemsControl CreateList()
    {
        var list = ShellAppearance.ViewportList().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = 64 }).Background(Color.Transparent).BorderThickness(0)
            .Padding(0).ItemPadding(new Thickness(0));
        CompactTrackRow Row(Grid root) => rowState.CompactTrackRows.First(row => row.Root == root);
        list.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = rows.CreateCompactTrackRow(Play);
            context.Register("row", row.Root);
            context.Register("title", row.Title);
            context.Register("author", row.Author);
            context.Register("duration", row.Duration);
            TextBlock Stat(string name, int column)
            {
                var cell = new TextBlock().FontSize(14).CenterHorizontal().CenterVertical().Column(column);
                context.Register(name, cell);
                return cell;
            }
            return new LibraryItemMotion().Content(new Grid().Columns(Columns).Rows("*").Children(row.Root,
                Stat("plays", 1), Stat("likes", 2), Stat("reposts", 3), Stat("comments", 4), Stat("sharing", 5)));
        }, (view, track, _, context) =>
        {
            ResetRow(view, context);
            var row = Row(context.Get<Grid>("row"));
            rows.BindCompactTrackRow(row, track);
            row.PlayCountLine.IsVisible = false;
            row.Like.IsVisible = false;
            var old = BindMotion((LibraryItemMotion)view, track);
            if (old.Title != track.Title) SetValue(row.Title, old.Title, track.Title);
            if (old.Author != track.Author) SetValue(row.Author, old.Author, track.Author);
            if (old.DurationSeconds != track.DurationSeconds)
                SetValue(row.Duration, TrackText.FormatTime(old.DurationSeconds), TrackText.FormatTime(track.DurationSeconds));
            SetCount(context.Get<TextBlock>("plays"), old.PlaybackCount, track.PlaybackCount);
            SetCount(context.Get<TextBlock>("likes"), old.LikesCount, track.LikesCount);
            SetCount(context.Get<TextBlock>("reposts"), old.RepostsCount, track.RepostsCount);
            SetCount(context.Get<TextBlock>("comments"), old.CommentCount, track.CommentCount);
            SetValue(context.Get<TextBlock>("sharing"), Visibility(old.Sharing), Visibility(track.Sharing));
        }, (view, _, _, context) =>
        {
            ResetRow(view, context);
            rows.BindCompactTrackRow(Row(context.Get<Grid>("row")), null);
        });
        return list;
    }
}
