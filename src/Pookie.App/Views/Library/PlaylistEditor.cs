using Pookie.Localization;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Owns the editable playlist draft and commits metadata before uploading optional artwork.</summary>
internal sealed partial class PlaylistEditor(LibraryDialogContext context, PlaylistEdits edits) : IDisposable
{
    internal ModalDialog Dialog = null!;
    internal TextBox Name = null!;
    internal MultiLineTextBox Description = null!;
    internal PlaylistPrivacySelector Privacy = null!;
    private TextBlock Message = null!;
    private StackPanel Fields = null!;
    internal Button SaveButton = null!;
    private LibraryItem? Target;
    private WebSession? Session;
    internal bool IsPrivate;

    internal void Close()
    {
        if (Session is { } session && Target?.Playlist is { } playlist && edits.IsPending(session, playlist.Id)) return;
        ReleaseType.CloseMenu(); License.CloseMenu();
        Dialog?.Close(); Target = null; Session = null;
    }

    internal void Reset()
    {
        ReleaseType?.CloseMenu(); License?.CloseMenu();
        Dialog?.Close(immediate: true); Target = null; Session = null;
    }

    internal void Open()
    {
        if (!edits.CanEdit()) return;
        Target = edits.Displayed; Session = context.Api.Session;
        var playlist = Target!.Playlist!;
        LoadingFields = true;
        ClearPlaylistEditArtwork();
        Name.Text = playlist.Title; Description.Text = playlist.Description ?? "";
        IsPrivate = playlist.Sharing == "private";
        OriginalPermalink = playlist.Permalink ?? playlist.PermalinkUrl?.Split('/').LastOrDefault() ?? "";
        Permalink.Placeholder = OriginalPermalink;
        OriginalDate = PlaylistEditDateValue(playlist);
        OriginalType = playlist.PlaylistType ?? (playlist.IsAlbum ? "album" : "playlist");
        Permalink.Text = OriginalPermalink; Date.Text = OriginalDate;
        Genre.Text = playlist.Genre ?? ""; Tags.Text = playlist.TagList ?? "";
        Buy.Text = playlist.PurchaseUrl ?? ""; Label.Text = playlist.LabelName ?? "";
        ReleaseType.Select(OriginalType); License.Select(playlist.License ?? "all-rights-reserved");
        Tracks.Clear(); Tracks.AddRange(playlist.Tracks);
        OrderComplete = PlaylistDraftRequest.HasAllTracks(playlist);
        RenderPlaylistEditTracks(); Tab.Value = 0; Pages.Show(0, animate: false);
        context.Covers.SetCollectionArtwork(Artwork, Target);
        var artworkTarget = Target;
        var artworkSession = Session;
        context.Run(async () =>
        {
            var image = await context.Images.GetCollectionArtworkAsync(artworkTarget);
            if (!context.Disposed() && Target == artworkTarget && Session == artworkSession && ArtworkBytes == null)
                context.Covers.SetCollectionArtwork(Artwork, artworkTarget, image, finished: true);
        });
        SetPlaylistEditMessage(""); LoadingFields = false;
        Refresh();
        PreparePlaylistEditAccess();
        Dialog.Show();
    }

    internal void Refresh()
    {
        if (SaveButton == null) return;
        var target = Target?.Playlist;
        var busy = ChoosingArtwork || Session is { } session && target != null && edits.IsPending(session, target.Id);
        Fields.IsEnabled = Tabs.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        Privacy.Select(IsPrivate);
        var request = target == null ? null : BuildRequest(target);
        ValidatePlaylistEdit(request);
        var dirty = target != null && request != null && PlaylistEditorDirty(target, request);
        SaveReveal.Show(dirty, animate: Dialog.IsOpen && !Dialog.Running);
        var available = !busy && target != null && context.Api.Session == Session;
        TrackButtons.SetAvailability(SaveButton, dirty && request?.IsValid() == true && available, busy);
        Fit();
    }

    private PlaylistUpdateRequest BuildRequest(SoundCloudPlaylist playlist)
    {
        return PlaylistDraftRequest.Create(context.User()?.Id ?? 0, playlist, Name.Text, Description.Text,
            IsPrivate, Tracks, PlaylistEditMetadata(playlist));
    }

    private bool PlaylistEditorDirty(SoundCloudPlaylist playlist, PlaylistUpdateRequest request) =>
        request.Title != playlist.Title || request.Description != (playlist.Description ?? "") || request.Sharing != playlist.Sharing ||
        request.TrackIds != null || request.Metadata != null || ArtworkBytes != null;

    internal async Task SaveAsync()
    {
        if (!SaveButton.IsEnabled || Target is not { Playlist: { } playlist } item || Session is not { } session || context.Api.Session != session || context.User() is not { } user ||
            !edits.TryBegin(session, playlist.Id)) return;
        var request = BuildRequest(playlist);
        var artwork = ArtworkBytes;
        var confirmed = false;
        SetPlaylistEditMessage(""); Refresh();
        try
        {
            var updated = await context.Api.UpdatePlaylistAsync(request, context.Lifetime);
            confirmed = true;
            if (context.Disposed() || context.Api.Session != session) return;
            context.InvalidatePlaylist(playlist.Id);
            edits.Apply(item, updated);
            // Keep confirmed metadata as the new baseline if a subsequent
            // artwork upload fails. Retrying must not restore old metadata.
            Target = item with { Playlist = updated };
            OriginalPermalink = updated.Permalink ?? updated.PermalinkUrl?.Split('/').LastOrDefault() ?? "";
            Permalink.Placeholder = OriginalPermalink;
            OriginalDate = PlaylistEditDateValue(updated);
            OriginalType = updated.PlaylistType ?? (updated.IsAlbum ? "album" : "playlist");
            if (artwork != null)
            {
                var withArtwork = await context.Api.SetPlaylistArtworkAsync(user.Id, playlist.Id, artwork, context.Lifetime);
                if (context.Disposed() || context.Api.Session != session) return;
                edits.Apply(item, withArtwork);
            }
            Dialog.Close(); Target = null; Session = null;
            await edits.RefreshAsync(session);
            if (!context.Disposed() && context.Api.Session == session) context.Status.Value = UiText.Get("playlist.status.saved");
        }
        catch (Exception error)
        {
            if (!context.Disposed() && context.Api.Session == session)
            {
                context.InvalidatePlaylist(playlist.Id, details: !confirmed);
                context.Status.Value = confirmed ? UiText.Compose($"{UiText.Get("playlist.edit.mainChangesSaved")}{context.FriendlyError(error)}") : context.FriendlyError(error);
                if (Target?.Playlist?.Id == playlist.Id) SetPlaylistEditMessage(confirmed
                    ? UiText.Compose($"{UiText.Get("playlist.edit.mainChangesSaved")}{context.FriendlyError(error)}") : context.FriendlyError(error));
            }
        }
        finally
        {
            edits.Finish(session, playlist.Id);
            if (!context.Disposed()) Refresh();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Reset();
        StagedArtwork?.Dispose();
        StagedArtwork = null;
        ArtworkBytes = null;
        Tracks.Clear();
    }
}
