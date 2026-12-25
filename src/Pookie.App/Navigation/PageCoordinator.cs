using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Page entry points. History reloads preserve the original section, query and chart.</summary>
internal sealed record PageDestinations(
    Func<Task> Home, Func<Task> Feed, Func<Task> Chats, Func<SettingsSection> ActiveSettings,
    Func<SettingsSection, Task> Settings, Func<bool, Task> Likes, Action ShowTracks,
    Func<Page, Task> Library, Func<LibraryItem, Task> Item, Func<string, SearchSection, Task> Search,
    Func<SoundCloudTrack, TrackSection, ChartOrigin?, Task> Track, Func<SoundCloudUser, UserSection, Task> Profile,
    Func<Task> Studio)
{
    internal Task OpenAsync(Page target)
    {
        switch (target)
        {
            case Page.Home: return Home();
            case Page.Feed: return Feed();
            case Page.Studio: return Studio();
            case Page.Chats: return Chats();
            case Page.Settings: return Settings(ActiveSettings());
            case Page.Library: return Likes(false);
            case Page.LibraryTracks: ShowTracks(); return Task.CompletedTask;
            default: return NavigationRoute.IsCollectionPage(target) ? Library(target) : Task.CompletedTask;
        }
    }

    internal Task ReloadAsync(NavigationRoute route)
    {
        if (route.Track is { } track) return Track(track, route.TrackSection, route.OriginChart);
        if (route.Page == Page.UserProfile && route.Item?.User is { } user) return Profile(user, route.UserSection);
        if (route.Item is { } item) return Item(item);
        if (route.Search is { } search) return Search(search, route.Section);
        if (route.Page == Page.Settings) return Settings(route.SettingsSection);
        if (route.Page == Page.LibraryTracks) return Likes(true);
        return OpenAsync(route.Page);
    }
}

/// <summary>Sequences page activation, load completion, history restoration and stale response handling.</summary>
internal sealed class PageCoordinator(
    NavigationController<NavigationRoute, NavigationSnapshot> history, PageDestinations destinations,
    Func<bool> canNavigate, Func<bool> disposed, Func<NavigationSnapshot> capture, Action<Page, bool> activate,
    Action<double> scroll, Action<Page, Exception> reportFailure, Action<Page> finish,
    Action<NavigationRoute, NavigationSnapshot> restore, Func<NavigationRoute, NavigationSnapshot, Task> refresh,
    TimeProvider clock)
{
    internal static readonly TimeSpan Freshness = TimeSpan.FromMinutes(2);
    private DateTimeOffset feedRefreshAttempt;

    internal bool TryRefreshFeed(DateTimeOffset lastChecked)
    {
        var now = clock.GetUtcNow();
        if (now - lastChecked < Freshness || now - feedRefreshAttempt < TimeSpan.FromSeconds(30)) return false;
        feedRefreshAttempt = now;
        return true;
    }

    internal Task OpenAsync(Page target) => canNavigate() ? destinations.OpenAsync(target) : Task.CompletedTask;

    internal long Begin(NavigationRoute route, bool pending = false)
    {
        var generation = history.Begin(route, capture(), pending);
        activate(route.Page, false);
        return generation;
    }

    internal async Task LoadAsync(NavigationRoute route, Func<long, Task> action)
    {
        if (!canNavigate()) return;
        var generation = Begin(route, pending: true);
        bool Current() => generation == history.Generation && !disposed();
        try
        {
            // Let the page install its loading view before resetting the viewport.
            var load = action(generation);
            if (Current()) scroll(0);
            await load;
        }
        catch (Exception) when (!Current()) { return; }
        catch (Exception error)
        {
            reportFailure(route.Page, error);
            throw;
        }
        finally
        {
            if (Current())
            {
                history.Complete(generation);
                finish(route.Page);
            }
        }
    }

    internal async Task MoveAsync(int offset)
    {
        if (!canNavigate() || !history.Move(offset, capture)) return;
        var entry = history.Current;
        activate(entry.Route.Page, true);
        if (entry.Pending || entry.Snapshot == null)
        {
            await destinations.ReloadAsync(entry.Route);
            return;
        }
        var state = entry.Snapshot;
        restore(entry.Route, state);
        scroll(state.Scroll);
        await refresh(entry.Route, state);
    }
}
