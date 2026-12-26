using Aprillz.MewUI;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatVideoLiveUiAsync()
    {
        try
        {
            var peer = Environment.GetEnvironmentVariable("POOKIE_CHAT_VIDEO_LIVE_PEER")
                ?? throw new InvalidOperationException("Set POOKIE_CHAT_VIDEO_LIVE_PEER to the explicitly authorized chat recipient.");
            var path = Environment.GetEnvironmentVariable("POOKIE_CHAT_VIDEO_FIXTURE")
                ?? throw new InvalidOperationException("Set POOKIE_CHAT_VIDEO_FIXTURE to a local video.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var savedVault = SessionVault.Open(new AppDataPaths());
            var account = savedVault.Load() ?? throw new InvalidOperationException("No saved account for the live chat video check.");
            _account.AttachBrowser(new NativeBrowserSession(Window, account));
            _identity.User = await _identity.BrowserSession!.GetMeAsync(timeout.Token);
            _runtime.Api.Session = _identity.BrowserSession.Account; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync();
            await _navigation.PageCoordinator.OpenAsync(Page.Chats);
            for (var pageIndex = 0; pageIndex < 5 && _chat.Page.Data.ListCursor != null && !_chat.Page.Data.Conversations.Any(c => c.Recipient.Username.Equals(peer, StringComparison.OrdinalIgnoreCase)); pageIndex++)
                await _chat.Page.Data.LoadMoreAsync();
            var conversation = _chat.Page.Data.Conversations.FirstOrDefault(c => c.Recipient.Username.Equals(peer, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("The authorized chat recipient was not found.");
            await _chat.Page.Data.SelectAsync(conversation.Recipient);
            await WaitForTrackPageLiveAsync(() => _chat.Page.Messages.Items.Count > 0 && _chat.Page.Columns.ActualWidth > 760);
            Console.WriteLine($"VIDEO_LIVE_CHAT_READY: rows={_chat.Page.Messages.Items.Count}, viewport={Window.ClientSize}");
            VerifyChatVideoDirtyClip();
            await VerifyChatVideoPlaybackBackdropAsync(path);
            Console.WriteLine("VIDEO_LIVE_CHAT_OK: real session/chat, local video playback, no message sends");
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("VIDEO_LIVE_CHAT_FAILED: " + error); }
        finally { Window.Close(); }
    }
}
