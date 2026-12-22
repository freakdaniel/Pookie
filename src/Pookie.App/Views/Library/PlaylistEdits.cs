using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record PlaylistEditBindings(LibraryPageState State, LibraryOverview Overview, ObservableValue<Page> Page,
    Func<long> Generation, Action Render, Action RefreshOverview, Func<long, Task> DeletedAsync);

/// <summary>Coordinates playlist writes from both the editor and collection actions, keyed by session and playlist.</summary>
internal sealed class PlaylistEdits(LibraryDialogContext context, PlaylistEditBindings ui)
{
    internal LibraryItem? Displayed => ui.State.Displayed;
    private readonly HashSet<(WebSession Session, long Playlist)> pending = [];

    internal bool IsPending(WebSession session, long id) => pending.Contains((session, id));
    internal bool TryBegin(WebSession session, long id) => pending.Add((session, id));
    internal void Finish(WebSession session, long id) => pending.Remove((session, id));

    internal bool CanEdit() => !context.Demo && ui.Page.Value == Page.LibraryCollection && context.User() is { } user &&
        context.Api.Session is { } session && ui.State.Displayed is { Playlist: { Id: > 0, IsSystemPlaylist: false } playlist } &&
        playlist.User?.Id == user.Id && !IsPending(session, playlist.Id);

    internal bool HasCompleteOrder() => ui.State.Displayed?.Playlist is { } playlist &&
        PlaylistDraftRequest.HasAllTracks(playlist) && ui.State.Collection?.Items.Length == playlist.Tracks.Length;

    internal async Task DeleteAsync(long playlistId, WebSession session)
    {
        if (!CanEdit() || ui.State.Displayed?.Playlist?.Id != playlistId ||
            context.Api.Session != session || context.User() is not { } user || !TryBegin(session, playlistId)) return;
        try
        {
            await context.Api.DeletePlaylistAsync(user.Id, playlistId, context.Lifetime);
            if (context.Disposed() || context.Api.Session != session) return;
            context.InvalidatePlaylist(playlistId);
            await ui.DeletedAsync(playlistId);
            await RefreshAsync(session);
            if (!context.Disposed() && context.Api.Session == session) context.Status.Value = UiText.Get("playlist.status.deleted");
        }
        catch (Exception error)
        {
            if (!context.Disposed() && context.Api.Session == session)
            {
                context.InvalidatePlaylist(playlistId);
                context.Status.Value = context.FriendlyError(error);
            }
        }
        finally { Finish(session, playlistId); }
    }

    internal void Apply(LibraryItem previous, SoundCloudPlaylist playlist)
    {
        var item = LibraryData.FromPlaylist(playlist) with { Key = previous.Key };
        var tracks = playlist.Tracks.Where(track => !string.IsNullOrWhiteSpace(track.Title)).ToArray();
        ui.State.Details[previous.Key] = new(item, new(tracks, null));
        if (ui.Page.Value != Page.LibraryCollection || ui.State.Displayed?.Key != previous.Key) return;
        ui.State.Collection = new(tracks.Select(LibraryItem.FromTrack).ToArray(), null);
        ui.State.Title.Value = item.Title;
        ui.Render();
    }

    internal async Task ReloadAsync(LibraryItem item, WebSession session)
    {
        var generation = ui.Generation();
        var detail = await context.Api.GetCollectionDetailAsync(item, context.Lifetime);
        if (context.Disposed() || context.Api.Session != session) return;
        ui.State.Details[item.Key] = detail;
        if (ui.Page.Value == Page.LibraryCollection && ui.State.Displayed?.Key == item.Key && ui.Generation() == generation)
        {
            ui.State.Collection = new(detail.Tracks.Tracks.Select(LibraryItem.FromTrack).ToArray(), detail.Tracks.NextHref);
            ui.State.Title.Value = detail.Item.Title; ui.Render();
        }
    }

    internal async Task RefreshAsync(WebSession session)
    {
        if (context.Disposed() || context.Api.Session != session) return;
        await ui.Overview.LoadAsync("collections");
        if (context.Disposed() || context.Api.Session != session) return;
        ui.RefreshOverview();
        if (ui.Page.Value is Page.LibraryPlaylists or Page.LibraryAlbums) ui.Render();
    }

    internal void AttachTrackEdits(FrameworkElement root, Func<SoundCloudTrack?> track, Func<int> position) =>
        CollectionMenus.AttachEdits(root, track, position, () => CanEdit() && HasCompleteOrder(),
            () => ui.State.Collection!.Items.Length, (selected, index, direction) =>
                context.Run(() => EditTrackAsync(selected, index, direction)));

    internal async Task EditTrackAsync(SoundCloudTrack track, int position, int direction)
    {
        if (!CanEdit() || ui.State.Displayed is not { Playlist: { } playlist } item || context.Api.Session is not { } session || context.User() is not { } user ||
            position < 0 || position >= ui.State.Collection!.Items.Length || ui.State.Collection.Items[position].Track?.Id != track.Id ||
            direction != 0 && (!HasCompleteOrder() || position + direction < 0 || position + direction >= ui.State.Collection.Items.Length) ||
            !TryBegin(session, playlist.Id)) return;
        try
        {
            SoundCloudPlaylist? updated = null;
            if (direction == 0) await context.Api.RemovePlaylistTrackAsync(user.Id, playlist.Id, track.Id, context.Lifetime);
            else
            {
                var ids = playlist.Tracks.Select(entry => entry.Id).ToArray(); var order = ids.ToArray();
                (order[position], order[position + direction]) = (order[position + direction], order[position]);
                updated = await context.Api.UpdatePlaylistAsync(new(user.Id, playlist.Id, playlist.Title, playlist.Description ?? "", playlist.Sharing ?? "private", order, ids), context.Lifetime);
            }
            if (context.Disposed() || context.Api.Session != session) return;
            context.InvalidatePlaylist(playlist.Id);
            if (updated != null) Apply(item, updated);
            else await ReloadAsync(item, session);
            await RefreshAsync(session);
            if (!context.Disposed() && context.Api.Session == session) context.Status.Value = direction == 0 ? UiText.Get("playlist.status.trackRemoved") : UiText.Get("playlist.status.orderSaved");
        }
        catch
        {
            if (!context.Disposed() && context.Api.Session == session) context.InvalidatePlaylist(playlist.Id);
            throw;
        }
        finally { Finish(session, playlist.Id); }
    }

    internal async Task PickArtworkAsync()
    {
        if (!CanEdit() || ui.State.Displayed is not { Playlist: { } playlist } item || context.Api.Session is not { } session || context.User() is not { } user) return;
        var files = await FileDialog.OpenFilesAsync(new OpenFileDialogOptions { Owner = context.Window(), Title = UiText.Get("playlist.artwork.label"), Multiselect = false,
            Filters = [new FileFilter(UiText.Get("artwork.limit.large"), "*.jpg", "*.jpeg")] }, context.Lifetime);
        if (files is not { Length: > 0 } || context.Disposed() || context.Api.Session != session || !TryBegin(session, playlist.Id)) return;
        try
        {
            var file = new FileInfo(files[0]);
            if (file.Length > 5 * 1024 * 1024) throw new ArgumentException(UiText.Get("artwork.validation.largeJpeg"));
            var bytes = await File.ReadAllBytesAsync(file.FullName, context.Lifetime);
            await Task.Run(() => Storage.ArtworkImage.Prepare(bytes), context.Lifetime);
            if (context.Disposed() || context.Api.Session != session) return;
            var updated = await context.Api.SetPlaylistArtworkAsync(user.Id, playlist.Id, bytes, context.Lifetime);
            if (context.Disposed() || context.Api.Session != session) return;
            context.InvalidatePlaylist(playlist.Id); Apply(item, updated);
            await RefreshAsync(session);
            if (!context.Disposed() && context.Api.Session == session) context.Status.Value = UiText.Get("playlist.artwork.updated");
        }
        finally { Finish(session, playlist.Id); }
    }
}
