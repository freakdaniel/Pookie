using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class FeedPresentation
{
    internal sealed record FeedState(FeedEntry[] Entries, string? Cursor, WebSession? Session, bool Loaded = false,
        int Pages = 1, DateTimeOffset Checked = default);
    internal FeedState? State;
    internal readonly ObservableValue<bool> FeedReposts = new(true);
    internal bool FeedLoading;

    internal long FeedFollowingRevision { get; private set; }

    private bool failedFeedAppend;
    internal string FeedError = "";

    internal ItemsControl FeedList { get; private set; } = null!;

    internal StackPanel FeedSidebar { get; private set; } = null!;

    internal LibrarySkeleton FeedSkeleton { get; private set; } = null!;

    internal TextBlock FeedEmpty { get; private set; } = null!;
    internal TextBlock FeedNotice { get; private set; } = null!;

    internal Button FeedRetry { get; private set; } = null!;
    internal Button FeedMore { get; private set; } = null!;

    internal FeedColumns FeedColumns { get; private set; } = null!;

    internal StackPanel FeedFilters { get; private set; } = null!;

    internal FrameworkElement FeedPageView()
    {
        // Both publication types have a 28px byline, 12px gap and 184px body.
        FeedList = ShellAppearance.ViewportList().Items(Array.Empty<FeedEntry>(), entry => entry.Key).ItemsLayout(new RowsLayout { ItemHeight = 256 })
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 0, 32));
        FeedList.ItemTemplate = new DelegateTemplate<FeedEntry>(context =>
        {
            var host = new StackPanel().Vertical().Spacing(12); context.Register("host", host); return host;
        }, (_, entry, _, context) => BindFeedPublication(context.Get<StackPanel>("host"), entry),
        (_, _, _, context) => ClearFeedPublication(context.Get<StackPanel>("host")));
        FeedSidebar = new StackPanel().Vertical().Spacing(28);
        FeedSkeleton = new LibrarySkeleton().Height(600);
        FeedSkeleton.ConfigureLoadingRow(Ui.LikesState.LikedArtworkSize, Ui.LikesState.LibraryColumns, LoadingRowStyle.Waveform);
        FeedEmpty = new TextBlock().FontSize(15).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).MaxWidth(560).Top();
        FeedNotice = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap);
        FeedRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.tryAgain")).FontSize(13).SemiBold(),
            () => Ui.Runtime.Run(() => LoadFeedAsync(failedFeedAppend)), TrackButtons.Glass, 36).Left();
        FeedMore = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.loadMore")).FontSize(13).SemiBold(),
            () => { Ui.Navigation.Pagination.Resume(); Ui.Runtime.Run(Ui.LoadNextVisiblePageAsync); }, TrackButtons.Glass, 36).Left();
        FeedFilters = new StackPanel().Horizontal().Spacing(24).Children(
            SectionTabs.Create(UiText.Get("feed.filter.allPosts"), FeedReposts, true, () => SetFeedReposts(true)),
            SectionTabs.Create(UiText.Get("feed.hideReposts"), FeedReposts, false, () => SetFeedReposts(false)));
        var main = new Grid().Columns("*").Rows("*").Children(FeedList, FeedSkeleton.Top(),
            new StackPanel().Vertical().Spacing(16).Top().Children(FeedEmpty, FeedMore));
        FeedColumns = new FeedColumns(main, FeedSidebar, () => Ui.ShellControls.ShellScroll.Bounds.Y + ShellHeader.HeaderHeight + 16).Initialize();
        return new DockPanel().LastChildFill().Spacing(24).Children(FeedFilters.DockTop(),
            new StackPanel().Vertical().Spacing(10).Children(FeedNotice, FeedRetry).DockTop(), FeedColumns);
    }

    internal Task OpenFeedAsync(bool force = false) => Ui.Navigation.PageCoordinator.LoadAsync(new(Page.Feed), async _ =>
    {
        if (State?.Session != Ui.Runtime.Api.Session) State = null;
        FeedError = "";
        RenderFeed();
        if (force || State?.Loaded != true || DateTimeOffset.UtcNow - State.Checked >= PageCoordinator.Freshness) await LoadFeedAsync();
    });

    internal async Task LoadFeedAsync(bool append = false)
    {
        if (Ui.Navigation.CurrentPage.Value != Page.Feed || FeedLoading || append && State?.Cursor == null) return;
        if (!Ui.Runtime.Demo && (Ui.Runtime.Api.Session == null || Ui.Identity.User == null)) { RenderFeed(); return; }
        var generation = Ui.Navigation.NavigationGeneration; var session = Ui.Runtime.Api.Session; var token = Ui.Navigation.History.Token;
        var followingRevision = FeedFollowingRevision;
        var cursor = append ? State?.Cursor : null;
        FeedLoading = true; FeedError = ""; RenderFeed();
        try
        {
            var entries = new List<FeedEntry>();
            if (append) entries.AddRange(State!.Entries);
            var pages = append ? State!.Pages : 0;
            var limit = append ? 1 : Math.Max(1, State?.Pages ?? 1);
            var cursors = new HashSet<string>();
            if (cursor != null) cursors.Add(cursor);
            for (int i = 0; i < limit; i++)
            {
                var result = Ui.Runtime.Demo ? new FeedPage(Ui.LikesState.Tracks.Select(track => new FeedEntry("demo:" + track.Id, LibraryItem.FromTrack(track), track.User, "track", track.CreatedAt)).ToArray(), null)
                    : await Ui.Runtime.Api.GetFeedActivitiesAsync(cursor, token);
                if (Ui.Runtime.IsDisposed || token.IsCancellationRequested || Ui.Navigation.CurrentPage.Value != Page.Feed || generation != Ui.Navigation.NavigationGeneration || session != Ui.Runtime.Api.Session || followingRevision != FeedFollowingRevision) return;
                entries.AddRange(result.Entries); pages++;
                cursor = result.NextHref;
                if (cursor == null || !cursors.Add(cursor)) { cursor = null; break; }
            }
            if (!append) Ui.Navigation.Pagination.Clear();
            State = new(entries.DistinctBy(entry => entry.Key).ToArray(), cursor, session, true, pages,
                append ? State!.Checked : DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        { if (generation == Ui.Navigation.NavigationGeneration && !Ui.Runtime.IsDisposed) { failedFeedAppend = append; FeedError = WindowFeedback.FriendlyError(error).TrimEnd('.'); throw; } }
        finally
        {
            if (generation == Ui.Navigation.NavigationGeneration && !Ui.Runtime.IsDisposed)
            {
                FeedLoading = false;
                RenderFeed();
                if (followingRevision != FeedFollowingRevision) Ui.Runtime.Run(() => LoadFeedAsync());
            }
        }
    }

    internal FeedEntry[] VisibleFeedEntries => (State?.Entries ?? []).Where(entry => FeedReposts.Value || !entry.IsRepost).ToArray();

    internal void SetFeedReposts(bool show)
    {
        FeedReposts.Value = show;
        Ui.Navigation.Pagination.Resume();
        Ui.ShellControls.ShellScroll.SetScrollOffsets(0, 0);
        RenderFeed();
    }

    internal void RenderFeed()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.Feed) return;
        var entries = VisibleFeedEntries;
        Ui.Lists.SetPageItems(FeedList, entries, LoadingRowStyle.Waveform);
        FeedSkeleton.IsVisible = FeedLoading && State?.Loaded != true && entries.Length == 0;
        FeedSkeleton.SetActive(FeedSkeleton.IsVisible);
        FeedEmpty.IsVisible = (!FeedLoading || State?.Loaded == true) && entries.Length == 0 && FeedError.Length == 0;
        FeedEmpty.Text = !Ui.Runtime.Demo && Ui.Identity.User == null ? UiText.Get("feed.signIn.description") :
            State?.Entries.Length > 0 && !FeedReposts.Value ? UiText.Get("feed.empty.onlyReposts") :
            UiText.Get("feed.empty.description");
        FeedNotice.Text = FeedError; FeedNotice.IsVisible = FeedRetry.IsVisible = FeedError.Length > 0;
        FeedRetry.IsEnabled = !FeedLoading;
        FeedMore.IsVisible = FeedEmpty.IsVisible && State?.Cursor != null;
        RenderFeedSidebar();
        Ui.Runtime.Run(() => Ui.Social.EnsureCollectionActionsAsync(entries.Any(entry => entry.Item.Playlist != null)));
    }

    internal async Task PlayFeedTrackAsync(SoundCloudTrack track)
    {
        var key = FeedReposts.Value ? "feed" : "feed:originals";
        if (Ui.Likes.IsCurrentTrack(track)) { await Ui.Playback.ToggleAsync(); return; }
        Ui.Queue.CaptureQueueOrigin();
        var data = VisibleFeedEntries.Select(entry => entry.Item.Track).OfType<SoundCloudTrack>().DistinctBy(value => value.Id).ToArray();
        Ui.Queue.StartQueueContext(new(key, UiText.Get("header.feed"), UiText.Get("queue.source.feed"), State?.Cursor,
            Kind: PlaybackContextKind.Feed), data.Length > 0 ? data : [track], track);
        await Ui.Playback.PlayAsync(track);
    }

    internal async Task SeekFeedTrackAsync(SoundCloudTrack track, double fraction)
    {
        if (Ui.PlaybackState.CurrentTrack?.Id != track.Id) await PlayFeedTrackAsync(track);
        await Ui.Rows.SeekLikedTrackAsync(track, fraction);
    }

    internal void InvalidateFollowing()
    {
        ++FeedFollowingRevision;
        if (State != null) State = State with { Checked = DateTimeOffset.MinValue };
    }
}
