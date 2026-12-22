using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyPrivateShareAsync(LibraryItem source)
    {
        var previous = api.BrowserTransport;
        var previousClipboard = sharing.Clipboard;
        var clipboard = new ShareClipboard(); sharing.Clipboard = clipboard;
        var fixture = new PrivateShareFixture(source.Playlist! with { Sharing = "private", SecretToken = "s-old", User = me,
            PermalinkUrl = "https://soundcloud.com/fixture/sets/private" });
        api.BrowserTransport = fixture;
        try
        {
            PrepareShareWidgetFixture();
            var item = LibraryData.FromPlaylist(fixture.Playlist);
            SetCollectionPresentation(item); RefreshCollectionActions();
            if (collectionSocialActions.IsVisible || collectionLike.IsEnabled || collectionRepost.IsEnabled)
                throw new InvalidOperationException("Private playlist retained social actions.");
            await TogglePlaylistActionAsync(fixture.Playlist, false);
            await TogglePlaylistActionAsync(fixture.Playlist, true);
            sharing.Open(item);
            await WaitForLikedLayoutAsync(() => !sharing.PrivateLoading && !sharing.Dialog.Running && !sharing.Content.Resizing);
            if (!sharing.PrivatePanel.IsVisible || !sharing.DestinationsPanel.IsVisible || sharing.Destinations.Any(button => !button.IsEnabled) || !sharing.AccessButton.IsVisible ||
                !sharing.Link.Text.EndsWith("/s-old") || !sharing.Copy.IsEnabled) throw new InvalidOperationException("Private share lost its secret link or owner actions.");
            sharing.CopyLink();
            if (clipboard.Text != sharing.Link.Text) throw new InvalidOperationException("Private copy used another address.");
            sharing.SelectTab(2, false);
            if (!sharing.EmbedCode.Text.Contains("secret_token%3Ds-old")) throw new InvalidOperationException("Widget lost the private token.");
            sharing.SelectTab(0, false);
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing);
            if (sharing.PrivateHint.Text.EndsWith('.') || sharing.AccessButton.Width != 48 ||
                !sharing.LinkGlass.IsAncestorOf(sharing.AccessButton) || sharing.TimeAction.IsVisible)
                throw new InvalidOperationException("Private reset is not an icon inside the link field or the hint retained its final dot.");
            Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
            CaptureUiPreview("share-private-playlist");
            RouteWaveformClick(SettingsCenter(sharing.AccessButton));
            if (sharing.AccessAction != ShareAccessAction.ResetSecret || fixture.Writes != 0) throw new InvalidOperationException("Reset skipped confirmation.");
            await WaitForLikedLayoutAsync(() => sharing.AccessPopup?.Reveal == 1 && sharing.AccessCancel.IsFocused);
            var bodyBounds = sharing.Content.Bounds;
            RouteShareKey(Key.Tab);
            if (!sharing.AccessConfirm.IsFocused) throw new InvalidOperationException("Reset popup lost its keyboard focus loop.");
            RouteShareKey(Key.Escape);
            if (sharing.AccessPopup!.IsOpen || !sharing.Dialog.IsOpen || fixture.Writes != 0)
                throw new InvalidOperationException("Escape reset the secret or closed the parent dialog.");
            await WaitForLikedLayoutAsync(() => !sharing.AccessPopup.IsVisible);
            RouteWaveformClick(SettingsCenter(sharing.AccessButton));
            await WaitForLikedLayoutAsync(() => sharing.AccessPopup.Reveal == 1);
            if (sharing.Content.Bounds != bodyBounds) throw new InvalidOperationException("Reset popup resized its parent dialog.");
            CaptureUiPreview("share-private-confirmation");
            fixture.ResetHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RouteWaveformClick(SettingsCenter(sharing.AccessConfirm));
            if (sharing.AccessPopup!.IsOpen || sharing.Copy.IsEnabled || sharing.Send.IsEnabled || sharing.EmbedCopy.IsEnabled || sharing.Destinations.Any(button => button.IsEnabled)) throw new InvalidOperationException("Old secret remained shareable while resetting.");
            sharing.Close(true); sharing.Open(item);
            if (sharing.Copy.IsEnabled) throw new InvalidOperationException("Reopening exposed an old secret during reset.");
            fixture.ResetHold.SetResult();
            await WaitForLikedLayoutAsync(() => !sharing.PrivateLoading && !sharing.SecretResetting && sharing.Copy.IsEnabled);
            if (fixture.Writes != 1 || !sharing.Link.Text.EndsWith("/s-new")) throw new InvalidOperationException("Reset was replayed or reopening retained stale metadata.");
            fixture.Fail = true; sharing.AccessAction = ShareAccessAction.ResetSecret;
            await sharing.ResetSecretAsync();
            if (sharing.Copy.IsEnabled || sharing.EmbedCopy.IsEnabled || sharing.AccessButton.IsEnabled) throw new InvalidOperationException("Uncertain reset re-enabled a stale link or another reset.");
            fixture.Fail = false;
            sharing.Close(true); sharing.Open(source);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running);
            if (sharing.PrivatePanel.IsVisible || !sharing.DestinationsPanel.IsVisible || sharing.Destinations.Any(button => !button.IsEnabled)) throw new InvalidOperationException("Public sharing retained private controls.");
            Console.WriteLine("PRIVATE_SHARE_UI_OK: social destinations for private and public playlists, secret copy/embed, owner confirmation, reset/reopen race and uncertain response");
        }
        finally { sharing.Close(true); api.BrowserTransport = previous; sharing.Clipboard = previousClipboard; SetCollectionPresentation(source); RefreshCollectionActions(); }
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
