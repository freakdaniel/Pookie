using Pookie.Localization;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class ChatSearchController
{
    internal void CancelScan() => historySearch?.Cancel();

    internal void OpenDetails()
    {
        CloseThread();
        findingMessages = false;
    }

    internal void CloseDetails(bool open)
    {
        if (open) CancelScan();
        findingMessages = ThreadSearchOpen || globalMessages && Field.Text.Length > 0;
    }

    internal async Task ScanMediaAsync(long peer, Func<Task> showMedia)
    {
        scanPeer = peer;
        await showMedia();
        await ScanHistoryAsync();
    }

    private void StartScan(string query, long? scope)
    {
        if (query.Length == 0)
        { historySearch?.Cancel(); scanKey = null; return; }
        var key = $"{Data.AccountId}:{scope}:{query}";
        if (key == scanKey) return;
        scanKey = key; scanPeer = scope; findingMessages = true;
        app.Run(ScanHistoryAsync);
    }

    private void RefreshActivity(bool busy)
    {
        if (GlobalSearchBusy == null || ThreadSearchBusy == null) return;
        ThreadSearchBusy.IsActive = ThreadSearchBusy.IsVisible = busy && ThreadSearchOpen;
        GlobalSearchBusy.IsActive = GlobalSearchBusy.IsVisible = busy && !ThreadSearchOpen && globalMessages;
        GlobalSearchIcon.IsVisible = !GlobalSearchBusy.IsVisible;
        foreach (var panel in new[] { ThreadSearchResults, GlobalSearchResults })
            foreach (var text in panel.Children.OfType<TextBlock>().Where(t => t.Tag as string == "chat.search.empty"))
                if ((ReferenceEquals(panel, ThreadSearchResults) ? MessageSearch.Text : Field.Text).Trim().Length > 0)
                    text.Text = busy ? UiText.Get("search.loading") : UiText.Get("search.empty");
    }

    private async Task ScanHistoryAsync()
    {
        if (Data.History is not { } store || app.User() == null || app.Api.Session == null) return;
        historySearch?.Cancel();
        historySearch?.Dispose();
        historySearch = CancellationTokenSource.CreateLinkedTokenSource(Data.ReadToken());
        var token = historySearch.Token;
        var account = Data.AccountId;
        var progressControl = HistoryProgress;
        bool IsCurrentScan() => Data.History == store && historySearch?.Token == token;

        HistoryLoading = true;
        RefreshActivity(findingMessages);
        HistoryProgress?.Text = UiText.Get(findingMessages ? "search.loading" : "chats.attachments.loading");
        HistoryProgress?.IsVisible = true;
        try
        {
            var incomplete = await Data.ScanHistoryAsync(store, account, scanPeer,
                pageLoaded: async total =>
                {
                    HistoryProgress?.Text = UiText.Format("chats.search.messagesChecked", total);
                    if (findingMessages) await SearchMessagesAsync(scanning: true);
                    else await ui.RefreshMedia();
                },
                peerLoaded: () => findingMessages ? SearchMessagesAsync(scanning: true) : Task.CompletedTask, token: token);
            if (!IsCurrentScan()) return;
            progressControl?.Text = UiText.Get(incomplete ? "chats.search.incomplete" : "search.status.complete");
            if (incomplete)
                (ThreadSearchOpen ? ThreadStatus : InboxStatus).Value = UiText.Get("chats.search.partialHistory");
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentScan()) HistoryProgress?.Text = UiText.Get("search.status.stopped");
        }
        catch (Exception error)
        {
            if (!IsCurrentScan()) return;
            (ThreadSearchOpen ? ThreadStatus : InboxStatus).Value = DescribeError(error);
            scanKey = null;
        }
        finally
        {
            if (IsCurrentScan() && Data.AccountId == account)
            {
                HistoryLoading = false;
                RefreshActivity(false);
                HistoryProgress?.IsVisible = false;
            }
        }
    }

    private string DescribeError(Exception error) => error is InvalidDataException ? UiText.Get("chats.attachment.readFailed") :
        error is IOException ? UiText.Get("files.readOrSaveFailed") : app.Error(error);
}
