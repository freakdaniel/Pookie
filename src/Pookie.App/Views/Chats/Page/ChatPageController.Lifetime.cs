using Pookie.App.Storage;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal bool Closing;

    internal async Task BeforeCloseAsync()
    {
        Closing = true;
        shell.Workspace().IsEnabled = shell.Workspace().IsHitTestVisible = false;
        Voice.InvalidatePlayback();
        Resources.CancelStarts(renew: false);
        Data.Polling.Cancel();
        try { await Voice.FinishBeforeCloseAsync(); RememberChatThread(); }
        finally
        {
            CancelChatReads();
            foreach (var row in ChatRows) MediaView.StopAnimations(row.Attachments);
            await Voice.StopPlaybackAsync();
            await Voice.RetireRecorderAsync();
            Data.RetireHistory();
            await Data.FlushAsync();
        }
    }
}
