using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly List<CompactTrackRow> compactTrackRows = [];

    private CompactTrackRow CreateCompactTrackRow(Action<SoundCloudTrack>? select = null, Color? secondary = null, bool queueRow = false, bool collectionRow = false, Action? open = null, bool dense = false, bool miniature = false)
    {
        var row = CompactTrackRow.Create(cover => covers.ArtworkLayer(cover, queueArtwork: queueRow),
            (cover, play) => covers.CreateCoverPlayback(cover, play, miniature ? 18 : 30, miniature ? 10 : 18,
                Color.FromArgb(170, 0, 0, 0)), select ?? SelectLibraryTrack, secondary, collectionRow, dense, miniature);
        var root = row.Root;
        var action = row.OpenButton;
        var like = row.Like;
        var title = row.Title;
        var author = row.Author;
        compactTrackRows.Add(row);
        if (!queueRow) trackMenu.Attach(root, () => row.Track, extraActions: true);
        if (!queueRow) row.RepostMenu = root.ContextMenu!.Items.OfType<MenuItem>().Last();
        if (collectionRow) playlistEdits.AttachTrackEdits(root, () => row.Track, () => row.SourceIndex);
        foreach (var button in new[] { action, row.PlaybackButton, like }) TrackCompactActionFocus(row, button);
        AttachUserLink(author, () => row.Track?.User);
        if (open == null) AttachTrackTitle(title, () => row.Track);
        else
        {
            title.Cursor = CursorType.Hand;
            title.MouseDown += args => { if (args.Button == MouseButton.Left) { args.Handled = true; open(); } };
        }
        action.Click += () =>
        {
            if (row.Track is not { } item) return;
            if (open != null) { open(); return; }
            if (queueRow) (select ?? SelectLibraryTrack)(item);
            else Run(() => OpenTrackFromRowAsync(item, root));
        };
        like.Click += () => { if (row.Track is { } item) Run(() => ToggleTrackLikeAsync(item)); };
        root.MouseEnter += _ => { row.Hovered = true; RefreshCompactTrackRow(row); };
        root.MouseLeave += _ => { row.Hovered = false; RefreshCompactTrackRow(row); };
        return row;
    }

    private void BindCompactTrackRow(CompactTrackRow row, SoundCloudTrack? track, bool loadArtwork = true)
    {
        if (track != null && Equals(row.Track, track)) { RefreshCompactTrackRow(row); return; }
        var sameTrack = track is { Id: > 0 } && row.Track?.Id == track.Id;
        var oldArtwork = row.Track?.ArtworkUrl ?? row.Track?.User?.AvatarUrl;
        if (!sameTrack && row.Root.IsFocusWithin) Window.FocusManager.ClearFocus();
        row.Track = track; row.Hovered = row.Root.IsMouseOver;
        if (!sameTrack)
        {
            row.Overlay.Reset();
            row.ShowActions(row.Hovered && !(LibraryPointerPaused && UsesCompactHoverPause(row)) && track != null, animate: false);
        }
        if (track == null)
        {
            row.EntryId = null; row.Hovered = false; row.HoverFill.Strength = 0;
            ++row.ArtworkGeneration; row.ArtworkRequest = null;
            covers.ClearCardArtwork(row.Cover);
            return;
        }
        row.ShowMetadata(track);
        var artwork = track.ArtworkUrl ?? track.User?.AvatarUrl;
        if (!sameTrack || artwork != oldArtwork || row.Cover.Source == null && loadArtwork)
        {
            ++row.ArtworkGeneration; row.ArtworkRequest = null;
            if (loadArtwork) Run(() => LoadCompactTrackArtworkAsync(row, artwork));
            else covers.SetCardArtwork(row.Cover, null, artwork);
        }
        RefreshCompactTrackRow(row);
    }

    private async Task<ImageSource?> LoadCompactTrackArtworkAsync(CompactTrackRow row, string? url,
        string fallback = Icons.MissingTrackArtwork)
    {
        if (disposed || row.Track == null) return null;
        var side = artworkLoader.CompactArtworkSide(row.Cover.Width);
        var current = row.ArtworkRequest is { } previous && previous.Url == url ? row.Cover.Source as ImageSource : null;
        row.ArtworkRequest = (url, fallback, side);
        var generation = ++row.ArtworkGeneration;
        var cached = artworkLoader.LibraryCoverCache.GetValueOrDefault(row.Track.Id) ??
            (url == null ? current : artworkLoader.CollectionImages.GetValueOrDefault(url));
        var request = artworkLoader.CompactArtworkAsync(url, side, cached);
        var loading = !request.IsCompletedSuccessfully;
        if (loading && current == null)
            covers.SetCardArtwork(row.Cover, cached, url, fallback);
        var source = await request;
        // A late thumbnail invalidates the entire moving row. Keep fetching in
        // parallel and commit it after the slide, if the row is still bound.
        if (loading && !disposed && generation == row.ArtworkGeneration)
            await fullPlayer.WaitForSlideAsync(row.Root);
        if (disposed || generation != row.ArtworkGeneration) return null;
        var artwork = source ?? current ?? cached;
        covers.SetCardArtwork(row.Cover, artwork, url, fallback, finished: true);
        return artwork;
    }

    private void RefreshCompactArtworkDpi()
    {
        foreach (var row in compactTrackRows)
            if (row.ArtworkRequest is { } request && request.Side != artworkLoader.CompactArtworkSide(row.Cover.Width))
                Run(() => LoadCompactTrackArtworkAsync(row, request.Url, request.Fallback));
    }

    private void RefreshCompactTrackRow(CompactTrackRow row)
    {
        if (row.Track is not { } track) return;
        var pauseHover = LibraryPointerPaused && UsesCompactHoverPause(row);
        var hovered = row.Hovered && !pauseHover;
        var showActions = hovered || row.Root.IsFocusWithin && Window.FocusManager.FocusedElement is Control focused && KeyboardFocusFeedback.IsVisible(focused);
        if (!showActions && row.Actions.IsFocusWithin) Window.FocusManager.ClearFocus();
        if (showActions && !row.Miniature && track.Id > 0) EnsureCompactTrackActions(row);
        if (row.RepostMenu != null) row.RepostMenu.Text = repostedIds.Contains(track.Id) ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost");
        // Explicit queue occurrences remain independently selectable; content
        // rows everywhere else show the globally active recording.
        var selected = row.EntryId is { } entryId ? playbackQueue.Current?.EntryId == entryId : IsCurrentTrack(track);
        var highlight = selected || hovered ? 1 : 0;
        if (pauseHover) row.HoverFill.SetStrengthImmediately(highlight);
        else row.HoverFill.Strength = highlight;
        row.Overlay.SetHovered(hovered, animate: !pauseHover);
        row.Overlay.SetPlaying(selected, isPlaying.Value, animate: !pauseHover);
        var liked = IsTrackLiked(track);
        TrackButtons.SetGlyph(row.Heart, liked ? "heart-filled" : "heart", liked ? LikedHeart : hovered ? Color.White : MutedIcon, animate: !pauseHover);
        TrackButtons.SetAvailability(row.Like, CanLikeTrack(track), IsLikePending(track));
        row.Like.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
        if (row.Repost is { } repost && row.RepostIcon is { } repostIcon)
        {
            var reposted = repostedIds.Contains(track.Id);
            TrackButtons.SetGlyph(repostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface, animate: !pauseHover);
            TrackButtons.SetAvailability(repost, CanRepostTrack(track), IsRepostPending(track));
            repost.Hint(reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
        }
        row.ShowActions(showActions, animate: !pauseHover);
    }
}
