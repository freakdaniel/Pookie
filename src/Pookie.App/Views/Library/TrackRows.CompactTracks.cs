using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackRows
{

    internal CompactTrackRow CreateCompactTrackRow(Action<SoundCloudTrack>? select = null, Color? secondary = null, bool queueRow = false, bool collectionRow = false, Action? open = null, bool dense = false, bool miniature = false)
    {
        var row = CompactTrackRow.Create(cover => Ui.Artwork.Covers.ArtworkLayer(cover, queueArtwork: queueRow),
            (cover, play) => Ui.Artwork.Covers.CreateCoverPlayback(cover, play, miniature ? 18 : 30, miniature ? 10 : 18,
                Color.FromArgb(170, 0, 0, 0)), select ?? Ui.Likes.SelectLibraryTrack, secondary, collectionRow, dense, miniature);
        var root = row.Root;
        var action = row.OpenButton;
        var like = row.Like;
        var title = row.Title;
        var author = row.Author;
        Ui.RowState.CompactTrackRows.Add(row);
        if (!queueRow) Ui.RowState.Menu.Attach(root, () => row.Track, extraActions: true);
        if (!queueRow) row.RepostMenu = root.ContextMenu!.Items.OfType<MenuItem>().Last();
        if (collectionRow) Ui.DialogsView.Edits.AttachTrackEdits(root, () => row.Track, () => row.SourceIndex);
        foreach (var button in new[] { action, row.PlaybackButton, like }) TrackCompactActionFocus(row, button);
        Ui.AttachUserLink(author, () => row.Track?.User);
        if (open == null) Ui.AttachTrackTitle(title, () => row.Track);
        else
        {
            title.Cursor = CursorType.Hand;
            title.MouseDown += args => { if (args.Button == MouseButton.Left) { args.Handled = true; open(); } };
        }
        action.Click += () =>
        {
            if (row.Track is not { } item) return;
            if (open != null) { open(); return; }
            if (queueRow) (select ?? Ui.Likes.SelectLibraryTrack)(item);
            else Ui.Runtime.Run(() => Ui.OpenTrackFromRowAsync(item, root));
        };
        like.Click += () => { if (row.Track is { } item) Ui.Runtime.Run(() => Ui.Social.ToggleTrackLikeAsync(item)); };
        root.MouseEnter += _ => { row.Hovered = true; RefreshCompactTrackRow(row); };
        root.MouseLeave += _ => { row.Hovered = false; RefreshCompactTrackRow(row); };
        return row;
    }

    internal void BindCompactTrackRow(CompactTrackRow row, SoundCloudTrack? track, bool loadArtwork = true)
    {
        if (track != null && Equals(row.Track, track)) { RefreshCompactTrackRow(row); return; }
        var sameTrack = track is { Id: > 0 } && row.Track?.Id == track.Id;
        var oldArtwork = row.Track?.ArtworkUrl ?? row.Track?.User?.AvatarUrl;
        if (!sameTrack && row.Root.IsFocusWithin) Ui.Runtime.Window.FocusManager.ClearFocus();
        row.Track = track; row.Hovered = row.Root.IsMouseOver;
        if (!sameTrack)
        {
            row.Overlay.Reset();
            row.ShowActions(row.Hovered && !(Ui.GetLibraryPointerPaused() && Ui.UsesCompactHoverPause(row)) && track != null, animate: false);
        }
        if (track == null)
        {
            row.GoPlusBadge.IsVisible = false;
            row.EntryId = null; row.Hovered = false; row.HoverFill.Strength = 0;
            ++row.ArtworkGeneration; row.ArtworkRequest = null;
            Ui.Artwork.Covers.ClearCardArtwork(row.Cover);
            return;
        }
        row.ShowMetadata(track);
        var artwork = track.ArtworkUrl ?? track.User?.AvatarUrl;
        if (!sameTrack || artwork != oldArtwork || row.Cover.Source == null && loadArtwork)
        {
            ++row.ArtworkGeneration; row.ArtworkRequest = null;
            if (loadArtwork) Ui.Runtime.Run(() => LoadCompactTrackArtworkAsync(row, artwork));
            else Ui.Artwork.Covers.SetCardArtwork(row.Cover, null, artwork);
        }
        RefreshCompactTrackRow(row);
    }

    internal async Task<ImageSource?> LoadCompactTrackArtworkAsync(CompactTrackRow row, string? url,
        string fallback = Icons.MissingTrackArtwork)
    {
        if (Ui.Runtime.IsDisposed || row.Track == null) return null;
        var side = Ui.Artwork.Loader.CompactArtworkSide(row.Cover.Width);
        var current = row.ArtworkRequest is { } previous && previous.Url == url ? row.Cover.Source as ImageSource : null;
        row.ArtworkRequest = (url, fallback, side);
        var generation = ++row.ArtworkGeneration;
        var cached = Ui.Artwork.Loader.LibraryCoverCache.GetValueOrDefault(row.Track.Id) ??
            (url == null ? current : Ui.Artwork.Loader.CollectionImages.GetValueOrDefault(url));
        var request = Ui.Artwork.Loader.CompactArtworkAsync(url, side, cached);
        var loading = !request.IsCompletedSuccessfully;
        if (loading && current == null)
            Ui.Artwork.Covers.SetCardArtwork(row.Cover, cached, url, fallback);
        var source = await request;
        // A late thumbnail invalidates the entire moving row. Keep fetching in
        // parallel and commit it after the slide, if the row is still bound.
        if (loading && !Ui.Runtime.IsDisposed && generation == row.ArtworkGeneration)
            await Ui.PlayerControls.Expanded.WaitForSlideAsync(row.Root);
        if (Ui.Runtime.IsDisposed || generation != row.ArtworkGeneration) return null;
        var artwork = source ?? current ?? cached;
        Ui.Artwork.Covers.SetCardArtwork(row.Cover, artwork, url, fallback, finished: true);
        return artwork;
    }

    internal void RefreshCompactArtworkDpi()
    {
        foreach (var row in Ui.RowState.CompactTrackRows)
            if (row.ArtworkRequest is { } request && request.Side != Ui.Artwork.Loader.CompactArtworkSide(row.Cover.Width))
                Ui.Runtime.Run(() => LoadCompactTrackArtworkAsync(row, request.Url, request.Fallback));
    }

    internal void RefreshCompactTrackRow(CompactTrackRow row)
    {
        if (row.Track is not { } track) return;
        var pauseHover = Ui.GetLibraryPointerPaused() && Ui.UsesCompactHoverPause(row);
        var hovered = row.Hovered && !pauseHover;
        var showActions = hovered || row.Root.IsFocusWithin && Ui.Runtime.Window.FocusManager.FocusedElement is Control focused && KeyboardFocusFeedback.IsVisible(focused);
        if (!showActions && row.Actions.IsFocusWithin) Ui.Runtime.Window.FocusManager.ClearFocus();
        if (showActions && !row.Miniature && track.Id > 0) EnsureCompactTrackActions(row);
        row.RepostMenu?.Text = Ui.Social.RepostedIds.Contains(track.Id) ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost");
        // Explicit queue occurrences remain independently selectable; content
        // rows everywhere else show the globally active recording.
        var selected = row.EntryId is { } entryId ? Ui.Queue.State.Current?.EntryId == entryId : Ui.Likes.IsCurrentTrack(track);
        var highlight = selected || hovered ? 1 : 0;
        if (pauseHover) row.HoverFill.SetStrengthImmediately(highlight);
        else row.HoverFill.Strength = highlight;
        row.PlaybackButton.IsEnabled = Ui.Queue.State.CanPlay(track);
        row.Overlay.SetHovered(hovered && row.PlaybackButton.IsEnabled, animate: !pauseHover);
        row.Overlay.SetPlaying(selected, Ui.PlaybackState.IsPlaying.Value, animate: !pauseHover);
        var liked = Ui.Social.IsTrackLiked(track);
        TrackButtons.SetGlyph(row.Heart, liked ? "heart-filled" : "heart", liked ? PlayerAppearance.LikedHeart : hovered ? Color.White : ShellAppearance.MutedIcon, animate: !pauseHover);
        TrackButtons.SetAvailability(row.Like, Ui.Social.CanLikeTrack(track), Ui.Social.IsLikePending(track));
        row.Like.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
        if (row.Repost is { } repost && row.RepostIcon is { } repostIcon)
        {
            var reposted = Ui.Social.RepostedIds.Contains(track.Id);
            TrackButtons.SetGlyph(repostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface, animate: !pauseHover);
            TrackButtons.SetAvailability(repost, Ui.Social.CanRepostTrack(track), Ui.Social.IsRepostPending(track));
            repost.Hint(reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
        }
        row.ShowActions(showActions, animate: !pauseHover);
    }
}
