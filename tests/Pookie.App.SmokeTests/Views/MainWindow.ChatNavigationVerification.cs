using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyBackgroundBadgeAsync(ChatFixtureTransport transport)
    {
        if (page.Value == Page.Chats || !preferences.ChatBackgroundRefresh) throw new InvalidOperationException("Expected background inbox.");
        await WaitForLikedLayoutAsync(() => chats.Data.ListLoaded && !chats.Data.InboxBusy, 6000);
        var reads = transport.ListReads;
        transport.AddIncoming("New before opening Chats");
        transport.FailThread = true;
        chats.Data.Polling.ResetDeadline();
        await WaitForLikedLayoutAsync(() => transport.ListReads > reads && !chats.Data.InboxBusy && chats.Header.Badge.IsVisible &&
            chats.Header.Badge.ActualWidth >= 18 && chats.Header.Count.Text.Length > 0, 6000);
        if (page.Value == Page.Chats || transport.ReadWrites != 0 || transport.ListReads != reads + 1)
            throw new InvalidOperationException("Background poll navigated, marked as read or fetched the inbox twice.");
        transport.FailThread = false;
        preferences = preferences with { ChatBackgroundRefresh = false };
        chats.Data.Polling.ResetDeadline();
        chats.Data.PollIfDue();
        if (transport.ListReads != reads + 1 || chats.Data.InboxBusy) throw new InvalidOperationException("Background refresh preference ignored.");
        preferences = preferences with { ChatBackgroundRefresh = true };
        Console.WriteLine("CHAT_BACKGROUND_BADGE_OK: incoming message on Home before first visit to Chats, no mark-read");
    }

    private async Task VerifyChatNavigationUiAsync()
    {
        try
        {
            var transport = new ChatFixtureTransport();
            chats.chatMedia.Dispose();chats.chatMedia=new(new ChatFixtureMediaHandler());
            api.Session = new("chatfixture", "fixture-token", "Test"); api.BrowserTransport = transport;
            me = new() { Id = 42, Username = "Ты" }; signedIn.Value = true;
            await ShowWorkspaceAsync();
            Window.Activate();await WaitForLikedLayoutAsync(()=>Window.IsActive);

            if (!chatDrawerUiSmoke)
            {
                await VerifyBackgroundBadgeAsync(transport);
                // The scrolling fixture below expects its original page of exactly 30 messages.
                transport = new ChatFixtureTransport();
                api.BrowserTransport = transport;
            }

            // Fractional pixel constraints must converge to a painted frame, including
            // the empty thread shown beside the inbox before a conversation is selected.
            foreach (var width in new[] { 1280, 1173, 1001, 820, 1280 })
            {
                Window.WindowSize = WindowSize.Resizable(width, 900, minWidth: 760, minHeight: 600);
                Console.WriteLine($"CHAT_NAVIGATION_OPEN: width={width}, dpi={Window.Dpi}");
                await pageCoordinator.OpenAsync(Page.Chats);
                chats.PollTimer.Stop();
                await WaitForLoginFrameAsync();
                await WaitForLikedLayoutAsync(() => chats.inboxView.Bindings.Count >= 2);
                if (chats.Data.Recipient != null || chats.Composer.Input.IsEnabled)
                    throw new InvalidOperationException("Opening the inbox selected a conversation or enabled its composer.");
                pageCoordinator.Begin(new(Page.Home));
                await WaitForLoginFrameAsync();
            }

            await pageCoordinator.OpenAsync(Page.Chats);
            chats.PollTimer.Stop();
            await chats.Data.SelectAsync(transport.Other);
            var viewer = (ScrollViewer)chats.chatMessagesView.FindVisualChild<ScrollViewer>()!;
            await WaitForLikedLayoutAsync(() => chats.Data.Messages.Count == 30 && !chats.chatScroll.ToBottom);
            await WaitForLoginFrameAsync();
            if (SmoothScroll.Maximum(viewer) - viewer.VerticalOffset > 2 / Window.DpiScale)
                throw new InvalidOperationException("Opening a conversation did not settle at its latest message.");
            await VerifyChatSmoothScrollAsync(viewer);

            viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer) * .45);
            await WaitForLoginFrameAsync();
            var anchor = chats.ChatRows.Where(row => row.Bound && row.Message != null &&
                    row.Root.Bounds.Bottom > viewer.Bounds.Y + 1 && row.Root.Bounds.Y < viewer.Bounds.Bottom)
                .OrderBy(row => row.Root.Bounds.Y).First();
            var anchorId = anchor.Message!.Id;
            var anchorY = anchor.Root.Bounds.Y - viewer.Bounds.Y;
            await chats.Data.SelectAsync(transport.Third);
            await WaitForLoginFrameAsync();
            await chats.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => chats.chatScroll.RestoreOffset == null && !chats.chatScroll.ToBottom);
            await WaitForLoginFrameAsync();
            var restored = chats.ChatRows.FirstOrDefault(row => row.Bound && row.Message?.Id == anchorId);
            if (restored == null || Math.Abs(restored.Root.Bounds.Y - viewer.Bounds.Y - anchorY) > 2 / Window.DpiScale)
                throw new InvalidOperationException("Switching conversations did not restore the visible history anchor.");

            chats.RequestChatBottom();
            await WaitForLikedLayoutAsync(() => !chats.chatScroll.ToBottom);
            var composerHeight = chats.Composer.Card.ActualHeight;
            chats.Composer.Input.Text = "Первая строка\nВторая строка\nТретья строка";
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Card.ActualHeight > composerHeight + 10);
            await WaitForLoginFrameAsync();
            if (SmoothScroll.Maximum(viewer) - viewer.VerticalOffset > 2 / Window.DpiScale)
                {
                    CaptureUiPreview("chats-composer-anchor-failure");
                    throw new InvalidOperationException($"Growing the composer moved the latest message out of view: offset={viewer.VerticalOffset}, max={SmoothScroll.Maximum(viewer)}, viewport={viewer.Bounds}, bottom={chats.chatScroll.WasAtBottom}, following={chats.chatScroll.ToBottom}, restore={chats.chatScroll.RestoreOffset}, width={chats.chatScroll.ViewportWidth}, height={chats.chatScroll.ViewportHeight}, composer={chats.Composer.Card.Bounds}.");
                }
            chats.Composer.Input.Text = "";
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && Math.Abs(chats.Composer.Card.ActualHeight - composerHeight) < 2 / Window.DpiScale);

            var messagesBeforeNavigation = chats.Data.Messages.Select(message => message.Id).ToHashSet();
            pageCoordinator.Begin(new(Page.Home));
            await WaitForLoginFrameAsync();
            await pageCoordinator.OpenAsync(Page.Chats);
            chats.PollTimer.Stop();
            await WaitForLoginFrameAsync();
            if (chats.Data.Recipient?.Id != transport.Other.Id || messagesBeforeNavigation.Except(chats.Data.Messages.Select(message => message.Id)).Any() || !chats.Composer.Input.IsEnabled)
                throw new InvalidOperationException("Reopening chats lost the selected conversation.");
            await VerifyChatDrawerStabilityAsync();
            if (!chatDrawerUiSmoke) await VerifyChatWorkspaceAsync(transport);
            Console.WriteLine($"UI_CHAT_NAVIGATION_OK: inbox, repeated navigation, resizing, history anchor, growing composer and bottom scroll; dpi={Window.Dpi}");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally { Window.Close(); }
    }
}
