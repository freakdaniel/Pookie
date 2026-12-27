using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class StudioPage(WindowRuntime runtime, WindowAccount identity, WindowNavigation navigation,
    PageLists lists, TrackRows rows, TrackRowState rowState, ProfilePresentation profiles, Action<string, Action> openExternal,
    PlaybackSessionState playbackState, PlaybackCoordinator playback, PlayerControls controls, WindowSettings options)
{
    internal StudioSnapshot? State { get; private set; }

    private int loadedPages;
    private long nextRefresh;
    internal bool Refreshing { get; private set; }

    internal Task OpenAsync() => navigation.PageCoordinator.LoadAsync(new(Page.Studio), generation =>
    {
        if (identity.User is not { Id: > 0 } user || runtime.Demo || runtime.Api.Session == null)
        {
            Reset();
            SetStatus(UiText.Get("auth.required.signInFirst"));
            return Task.CompletedTask;
        }

        if (State?.Owner.Id == user.Id)
        {
            Resume();
            return Task.CompletedTask;
        }

        Reset();
        ShowQuota(user.EffectiveUploadQuota, null);
        TrackLoading.Skeleton.MaxCompactRows = user.TrackCount is long count && count > 0 ? (int)Math.Min(count, 10) : 6;
        MetricsLoading.SetLoading(true);
        HeaderLoading.SetLoading(true);
        TrackLoading.SetLoading(true);
        return FetchAsync(generation, user.Id);
    });

    // History and the navigation button share one live snapshot for this account.
    internal void Resume()
    {
        if (TrackLoading.Loading) return;
        if (State == null || State.Owner.Id != identity.User?.Id) runtime.Run(OpenAsync);
        else
        {
            if (editor.IsVisible) Draft?.Resume();
            runtime.Run(RefreshAsync);
        }
    }

    internal Task RefreshIfDueAsync() => Environment.TickCount64 >= nextRefresh ? RefreshAsync() : Task.CompletedTask;

    private Task RefreshAsync()
    {
        // A failed first load has no snapshot yet. Retry it on the same schedule without reopening the page.
        if (Refreshing || navigation.PaginationLoading.Value || runtime.Demo || identity.User is not { Id: > 0 } user ||
            identity.BrowserSession?.Embedded?.IsBlocked == true || runtime.Api.Session == null ||
            (State != null && State.Owner.Id != user.Id) || !IsCurrent(navigation.NavigationGeneration, user.Id)) return Task.CompletedTask;
        return FetchAsync(navigation.NavigationGeneration, user.Id);
    }

    private async Task FetchAsync(long generation, long userId)
    {
        Refreshing = true;
        nextRefresh = Environment.TickCount64 + (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
        var token = navigation.History.Token;
        try
        {
            var owner = runtime.Api.GetMeAsync(token);
            var tracks = runtime.Api.GetUserSectionAsync(userId, "tracks", token: token);
            var totals = ReadInsightsAsync(token);
            await Task.WhenAll(owner, tracks);
            if (!IsCurrent(generation, userId)) return;
            if (owner.Result.Id != userId)
            {
                Reset();
                throw new SoundCloudException(UiText.Get("profile.readFailed"));
            }

            // Follow fresh cursors before publishing, so previously loaded rows never disappear between pages.
            var page = tracks.Result;
            var items = page.Items.ToList();
            var pages = 1;
            var visited = new HashSet<string>();
            while (pages < loadedPages && page.NextHref is { } cursor && visited.Add(cursor))
            {
                page = await runtime.Api.GetUserSectionAsync(userId, "tracks", cursor, token);
                if (!IsCurrent(generation, userId)) return;
                items.AddRange(page.Items);
                pages++;
            }
            var library = new LibraryPage(items.DistinctBy(item => item.Key).ToArray(), page.NextHref);
            // A slow analytics response must not hold the first page behind the loading skeleton.
            if (State == null && !totals.IsCompleted)
            {
                loadedPages = pages;
                Apply(new(owner.Result, library, null));
                runtime.Run(async () =>
                {
                    try
                    {
                        if (await totals is not { } insights || !IsCurrent(generation, userId) || State is not { Insights: null } current) return;
                        State = current with { Insights = insights };
                        ShowTotals(insights);
                    }
                    finally
                    {
                        if (IsCurrent(generation, userId)) MetricsLoading.SetLoading(false);
                    }
                });
                return;
            }
            var latest = await totals;
            if (!IsCurrent(generation, userId)) return;
            loadedPages = pages;
            Apply(new(owner.Result, library, latest ?? State?.Insights));
            MetricsLoading.SetLoading(false);
        }
        catch (Exception) when (!IsCurrent(generation, userId)) { }
        finally
        {
            if (generation == navigation.NavigationGeneration) Refreshing = false;
        }
    }

    private async Task<ArtistInsights?> ReadInsightsAsync(CancellationToken token)
    {
        try { return await runtime.Api.GetArtistInsightsAsync(token); }
        catch (OperationCanceledException) { return null; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or IOException)
        {
            Pookie.Logging.AppLog.Failure("Pookie.Studio", "Не удалось обновить статистику артиста", error, Serilog.Events.LogEventLevel.Warning);
            return null;
        }
    }

    internal async Task LoadMoreAsync(string cursor)
    {
        if (Refreshing || State is not { } current || current.Tracks.NextHref != cursor) return;
        var generation = navigation.NavigationGeneration;
        var next = await runtime.Api.GetUserSectionAsync(current.Owner.Id, "tracks", cursor, navigation.History.Token);
        if (!IsCurrent(generation, current.Owner.Id) || State is not { } latest || !ReferenceEquals(current.Tracks, latest.Tracks)) return;
        var items = current.Tracks.Items.Concat(next.Items).DistinctBy(item => item.Key).ToArray();
        loadedPages++;
        Apply(latest with { Tracks = new(items, next.NextHref) });
    }

    private bool IsCurrent(long generation, long userId) => !runtime.IsDisposed &&
        navigation.NavigationGeneration == generation && navigation.CurrentPage.Value == Page.Studio && identity.User?.Id == userId;

    private void Apply(StudioSnapshot snapshot)
    {
        var previous = State;
        State = snapshot;
        Search.Trigger.IsEnabled = true;
        DraftButton.IsEnabled = !picking;
        Draft?.UpdateQuota(snapshot.Owner.EffectiveUploadQuota);
        BeginChanges(previous, snapshot);
        ShowTotals(snapshot.Insights, previous?.Insights);
        ShowQuota(snapshot.Owner.EffectiveUploadQuota, previous?.Owner.EffectiveUploadQuota);
        ShowTracks(snapshot.Tracks);
    }

    internal bool Filtering => Search.Open && !string.IsNullOrWhiteSpace(Search.Field.Text);

    private void FilterChanged()
    {
        if (State == null) return;
        FinishChanges();
        navigation.Pagination.Resume();
        Search.SetLoading(Filtering && navigation.PaginationLoading.Value);
        ShowTracks(State.Tracks);
    }

    private void ShowTracks(LibraryPage page)
    {
        var tracks = page.Items.Select(item => item.Track).OfType<SoundCloudTrack>();
        SetTracks(Filtering ? tracks.Where(TrackFilter.CreateMatcher(Search.Field.Text)) : tracks);
        var empty = lists.PageItems[List].DataCount == 0;
        List.IsVisible = !empty || page.NextHref != null;
        SetStatus(List.IsVisible ? "" : UiText.Get(Filtering ? "search.empty" : "studio.empty"));
    }

    private void SetTracks(IEnumerable<SoundCloudTrack> tracks) =>
        lists.SetPageItems(List, tracks, LoadingRowStyle.Compact, SameRow, StatColumns);

    internal void Leave()
    {
        Refreshing = false;
        FinishChanges();
        Search.Reset();
        draftTransition.Stop();
        if (Draft?.Uploaded == true) ClearDraft();
        editor.Opacity = dashboard.Opacity = 1;
        Draft?.Suspend();
        QuotaPopup.Close(immediate: true, restoreFocus: false);
        FinishLoading(animate: false);
    }

    internal void FinishLoading(bool animate = true)
    {
        HeaderLoading.SetLoading(false, animate);
        TrackLoading.SetLoading(false, animate);
        // A successful first page may still be waiting for independent analytics.
        if (!animate || State == null) MetricsLoading.SetLoading(false, animate);
    }

    internal void Reset()
    {
        Leave();
        State = null;
        loadedPages = 0;
        ClearDraft();
        Search.Trigger.IsEnabled = false;
        DraftButton.IsEnabled = false;
        ShowTotals(null);
        ShowQuota(null, null);
        SetStatus("");
        SetTracks([]);
    }

    internal void ShowError(Exception error) => SetStatus(WindowFeedback.FriendlyError(error));

    private void Play(SoundCloudTrack track)
    {
        if (navigation.CurrentPage.Value == Page.Studio && State is { } state && state.Owner.Id == identity.User?.Id)
            runtime.Run(() => profiles.PlayProfileTrackAsync(state.Owner, UserSection.Tracks, state.Tracks, track));
    }
}
