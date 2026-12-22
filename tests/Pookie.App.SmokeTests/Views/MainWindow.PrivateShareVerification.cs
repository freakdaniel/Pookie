using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPrivateShareAsync(LibraryItem source)
    {
        var previous = _runtime.Api.BrowserTransport;
        var previousClipboard = _dialogsView.ShareDialog.Clipboard;
        var clipboard = new ShareClipboard(); _dialogsView.ShareDialog.Clipboard = clipboard;
        var fixture = new PrivateShareFixture(source.Playlist! with { Sharing = "private", SecretToken = "s-old", User = _identity.User,
            PermalinkUrl = "https://soundcloud.com/fixture/sets/private" });
        _runtime.Api.BrowserTransport = fixture;
        try
        {
            PrepareShareWidgetFixture();
            var item = LibraryData.FromPlaylist(fixture.Playlist);
            _collection.SetCollectionPresentation(item); _social.RefreshCollectionActions();
            if (_collectionView.CollectionSocialActions.IsVisible || _social.CollectionLike.IsEnabled || _social.CollectionRepost.IsEnabled)
                throw new InvalidOperationException("Private playlist retained social actions.");
            await _social.TogglePlaylistActionAsync(fixture.Playlist, false);
            await _social.TogglePlaylistActionAsync(fixture.Playlist, true);
            _dialogsView.ShareDialog.Open(item);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.PrivateLoading && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing);
            if (!_dialogsView.ShareDialog.PrivatePanel.IsVisible || !_dialogsView.ShareDialog.DestinationsPanel.IsVisible || _dialogsView.ShareDialog.Destinations.Any(button => !button.IsEnabled) || !_dialogsView.ShareDialog.AccessButton.IsVisible ||
                !_dialogsView.ShareDialog.Link.Text.EndsWith("/s-old") || !_dialogsView.ShareDialog.Copy.IsEnabled) throw new InvalidOperationException("Private share lost its secret link or owner actions.");
            _dialogsView.ShareDialog.CopyLink();
            if (clipboard.Text != _dialogsView.ShareDialog.Link.Text) throw new InvalidOperationException("Private copy used another address.");
            _dialogsView.ShareDialog.SelectTab(2, false);
            if (!_dialogsView.ShareDialog.EmbedCode.Text.Contains("secret_token%3Ds-old")) throw new InvalidOperationException("Widget lost the private token.");
            _dialogsView.ShareDialog.SelectTab(0, false);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing);
            if (_dialogsView.ShareDialog.PrivateHint.Text.EndsWith('.') || _dialogsView.ShareDialog.AccessButton.Width != 48 ||
                !_dialogsView.ShareDialog.LinkGlass.IsAncestorOf(_dialogsView.ShareDialog.AccessButton) || _dialogsView.ShareDialog.TimeAction.IsVisible)
                throw new InvalidOperationException("Private reset is not an icon inside the link field or the hint retained its final dot.");
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            CaptureUiPreview("share-private-playlist");
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessButton));
            if (_dialogsView.ShareDialog.AccessAction != ShareAccessAction.ResetSecret || fixture.Writes != 0) throw new InvalidOperationException("Reset skipped confirmation.");
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.AccessPopup?.Reveal == 1 && _dialogsView.ShareDialog.AccessCancel.IsFocused);
            var bodyBounds = _dialogsView.ShareDialog.Content.Bounds;
            RouteShareKey(Key.Tab);
            if (!_dialogsView.ShareDialog.AccessConfirm.IsFocused) throw new InvalidOperationException("Reset popup lost its keyboard focus loop.");
            RouteShareKey(Key.Escape);
            if (_dialogsView.ShareDialog.AccessPopup!.IsOpen || !_dialogsView.ShareDialog.Dialog.IsOpen || fixture.Writes != 0)
                throw new InvalidOperationException("Escape reset the secret or closed the parent dialog.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.AccessPopup.IsVisible);
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessButton));
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.AccessPopup.Reveal == 1);
            if (_dialogsView.ShareDialog.Content.Bounds != bodyBounds) throw new InvalidOperationException("Reset popup resized its parent dialog.");
            CaptureUiPreview("share-private-confirmation");
            fixture.ResetHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.AccessConfirm));
            if (_dialogsView.ShareDialog.AccessPopup!.IsOpen || _dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.Send.IsEnabled || _dialogsView.ShareDialog.EmbedCopy.IsEnabled || _dialogsView.ShareDialog.Destinations.Any(button => button.IsEnabled)) throw new InvalidOperationException("Old secret remained shareable while resetting.");
            _dialogsView.ShareDialog.Close(true); _dialogsView.ShareDialog.Open(item);
            if (_dialogsView.ShareDialog.Copy.IsEnabled) throw new InvalidOperationException("Reopening exposed an old secret during reset.");
            fixture.ResetHold.SetResult();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.PrivateLoading && !_dialogsView.ShareDialog.SecretResetting && _dialogsView.ShareDialog.Copy.IsEnabled);
            if (fixture.Writes != 1 || !_dialogsView.ShareDialog.Link.Text.EndsWith("/s-new")) throw new InvalidOperationException("Reset was replayed or reopening retained stale metadata.");
            fixture.Fail = true; _dialogsView.ShareDialog.AccessAction = ShareAccessAction.ResetSecret;
            await _dialogsView.ShareDialog.ResetSecretAsync();
            if (_dialogsView.ShareDialog.Copy.IsEnabled || _dialogsView.ShareDialog.EmbedCopy.IsEnabled || _dialogsView.ShareDialog.AccessButton.IsEnabled) throw new InvalidOperationException("Uncertain reset re-enabled a stale link or another reset.");
            fixture.Fail = false;
            _dialogsView.ShareDialog.Close(true); _dialogsView.ShareDialog.Open(source);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running);
            if (_dialogsView.ShareDialog.PrivatePanel.IsVisible || !_dialogsView.ShareDialog.DestinationsPanel.IsVisible || _dialogsView.ShareDialog.Destinations.Any(button => !button.IsEnabled)) throw new InvalidOperationException("Public sharing retained private controls.");
            Console.WriteLine("PRIVATE_SHARE_UI_OK: social destinations for private and public playlists, secret copy/embed, owner confirmation, reset/reopen race and uncertain response");
        }
        finally { _dialogsView.ShareDialog.Close(true); _runtime.Api.BrowserTransport = previous; _dialogsView.ShareDialog.Clipboard = previousClipboard; _collection.SetCollectionPresentation(source); _social.RefreshCollectionActions(); }
    }

    private sealed class PrivateShareFixture(SoundCloudPlaylist playlist) : ISoundCloudBrowserTransport
    {
        internal SoundCloudPlaylist Playlist = playlist;
        internal int Writes;
        internal bool Fail;
        internal TaskCompletionSource? ResetHold;
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(JsonSerializer.SerializeToDocument(Playlist, SoundCloudJson.Default.SoundCloudPlaylist));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected like");
        public async Task<JsonDocument> EditPlaylistAsync(PlaylistEditRequest request, CancellationToken cancellationToken = default)
        {
            Writes++;
            if (Fail) throw new HttpRequestException("Lost acknowledgement");
            if (ResetHold != null) await ResetHold.Task;
            Playlist = Playlist with { SecretToken = "s-new" };
            return JsonSerializer.SerializeToDocument(Playlist, SoundCloudJson.Default.SoundCloudPlaylist);
        }
    }
}
