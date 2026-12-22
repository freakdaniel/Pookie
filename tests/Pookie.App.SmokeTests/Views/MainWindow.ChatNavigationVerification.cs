using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyBackgroundBadgeAsync(ChatFixtureTransport transport)
    {
        if (_navigation.CurrentPage.Value == Page.Chats || !_options.Preferences.ChatBackgroundRefresh) throw new InvalidOperationException("Expected background inbox.");
        await WaitForLikedLayoutAsync(() => _chat.Page.Data.ListLoaded && !_chat.Page.Data.InboxBusy, 6000);
        var reads = transport.ListReads;
        transport.AddIncoming("New before opening Chats");
        transport.FailThread = true;
        _chat.Page.Data.Polling.ResetDeadline();
        await WaitForLikedLayoutAsync(() => transport.ListReads > reads && !_chat.Page.Data.InboxBusy && _chat.Page.Inbox.Header.Badge.IsVisible &&
            _chat.Page.Inbox.Header.Badge.ActualWidth >= 18 && _chat.Page.Inbox.Header.Count.Text.Length > 0, 6000);
        if (_navigation.CurrentPage.Value == Page.Chats || transport.ReadWrites != 0 || transport.ListReads != reads + 1)
            throw new InvalidOperationException("Background poll navigated, marked as read or fetched the inbox twice.");
        transport.FailThread = false;
        _options.Preferences = _options.Preferences with { ChatBackgroundRefresh = false };
        _chat.Page.Data.Polling.ResetDeadline();
        _chat.Page.Data.PollIfDue();
        if (transport.ListReads != reads + 1 || _chat.Page.Data.InboxBusy) throw new InvalidOperationException("Background refresh preference ignored.");
        _options.Preferences = _options.Preferences with { ChatBackgroundRefresh = true };
        Console.WriteLine("CHAT_BACKGROUND_BADGE_OK: incoming message on Home before first visit to Chats, no mark-read");
    }

    private async Task VerifyChatNavigationUiAsync()
    {
        try
        {
            var transport = new ChatFixtureTransport();
            _chat.Page.chatMedia.Dispose();_chat.Page.chatMedia=new(new ChatFixtureMediaHandler());
            _runtime.Api.Session = new("chatfixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Ты" }; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync();
            Window.Activate();await WaitForLikedLayoutAsync(()=>Window.IsActive);

            if (!chatDrawerUiSmoke)
            {
                await VerifyBackgroundBadgeAsync(transport);
                // The scrolling fixture below expects its original page of exactly 30 messages.
                transport = new ChatFixtureTransport();
                _runtime.Api.BrowserTransport = transport;
            }

            // Fractional pixel constraints must converge to a painted frame, including
            // the empty thread shown beside the inbox before a conversation is selected.
            foreach (var width in new[] { 1280, 1173, 1001, 820, 1280 })
            {
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 760, minHeight: 600);
                Console.WriteLine($"CHAT_NAVIGATION_OPEN: width={width}, dpi={Window.Dpi}");
                await _navigation.PageCoordinator.OpenAsync(Page.Chats);
                _chat.Page.Session.PollTimer.Stop();
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => _chat.Page.Inbox.View.Bindings.Count >= 2);
                if (_chat.Page.Data.Recipient != null || _chat.Page.Composer.Input.IsEnabled)
                    throw new InvalidOperationException("Opening the inbox selected a conversation or enabled its composer.");
                _navigation.PageCoordinator.Begin(new(Page.Home));
                await WaitForLoginFrameAsync();
            }

            await _navigation.PageCoordinator.OpenAsync(Page.Chats);
            _chat.Page.Session.PollTimer.Stop();
            await _chat.Page.Data.SelectAsync(transport.Other);
            var viewer = (ScrollViewer)_chat.Page.Messages.Control.FindVisualChild<ScrollViewer>()!;
            await WaitForLikedLayoutAsync(() => _chat.Page.Data.Messages.Count == 30 && !_chat.Page.Scroll.State.ToBottom);
            await WaitForLoginFrameAsync();
            if (SmoothScroll.Maximum(viewer) - viewer.VerticalOffset > 2 / Window.DpiScale)
                throw new InvalidOperationException("Opening a conversation did not settle at its latest message.");
            await VerifyChatSmoothScrollAsync(viewer);

            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer) * .45);
            await WaitForLoginFrameAsync();
            var anchor = _chat.Page.Messages.Rows.Where(row => row.Bound && row.Message != null &&
                    row.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && row.Root.Bounds.Y < viewer.Bounds.Bottom)
                .OrderBy(row => row.Root.Bounds.Y).First();
            var anchorId = anchor.Message!.Id;
            var anchorY = anchor.Root.Bounds.Y - viewer.Bounds.Y;
            await _chat.Page.Data.SelectAsync(transport.Third);
            await WaitForLoginFrameAsync();
            await _chat.Page.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => _chat.Page.Scroll.State.RestoreOffset == null && !_chat.Page.Scroll.State.ToBottom);
            await WaitForLoginFrameAsync();
            var restored = _chat.Page.Messages.Rows.FirstOrDefault(row => row.Bound && row.Message?.Id == anchorId);
            if (restored == null || Math.Abs(restored.Root.Bounds.Y - viewer.Bounds.Y - anchorY) > 2 / Window.DpiScale)
                throw new InvalidOperationException("Switching conversations did not restore the visible history anchor.");

            _chat.Page.Scroll.RequestBottom();
            await WaitForLikedLayoutAsync(() => !_chat.Page.Scroll.State.ToBottom);
            var composerHeight = _chat.Page.Composer.Card.ActualHeight;
            _chat.Page.Composer.Input.Text = "Первая строка\nВторая строка\nТретья строка";
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Card.ActualHeight > composerHeight + 10);
            await WaitForLoginFrameAsync();
            if (SmoothScroll.Maximum(viewer) - viewer.VerticalOffset > 2 / Window.DpiScale)
                {
                    CaptureUiPreview("chats-composer-anchor-failure");
                    throw new InvalidOperationException($"Growing the composer moved the latest message out of view: offset={viewer.VerticalOffset}, max={SmoothScroll.Maximum(viewer)}, viewport={viewer.Bounds}, bottom={_chat.Page.Scroll.State.WasAtBottom}, following={_chat.Page.Scroll.State.ToBottom}, restore={_chat.Page.Scroll.State.RestoreOffset}, width={_chat.Page.Scroll.State.ViewportWidth}, height={_chat.Page.Scroll.State.ViewportHeight}, composer={_chat.Page.Composer.Card.Bounds}.");
                }
            _chat.Page.Composer.Input.Text = "";
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && Math.Abs(_chat.Page.Composer.Card.ActualHeight - composerHeight) < 2 / Window.DpiScale);

            var messagesBeforeNavigation = _chat.Page.Data.Messages.Select(message => message.Id).ToHashSet();
            _navigation.PageCoordinator.Begin(new(Page.Home));
            await WaitForLoginFrameAsync();
            await _navigation.PageCoordinator.OpenAsync(Page.Chats);
            _chat.Page.Session.PollTimer.Stop();
            await WaitForLoginFrameAsync();
            if (_chat.Page.Data.Recipient?.Id != transport.Other.Id || messagesBeforeNavigation.Except(_chat.Page.Data.Messages.Select(message => message.Id)).Any() || !_chat.Page.Composer.Input.IsEnabled)
                throw new InvalidOperationException("Reopening chats lost the selected conversation.");
            await VerifyChatDrawerStabilityAsync();
            if (!chatDrawerUiSmoke) await VerifyChatWorkspaceAsync(transport);
            Console.WriteLine($"UI_CHAT_NAVIGATION_OK: inbox, repeated navigation, resizing, history anchor, growing composer and bottom scroll; dpi={Window.Dpi}");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally { Window.Close(); }
    }
}
