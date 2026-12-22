using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatReplyUiAsync(ChatMessage target)
    {
        // Saved-message/selection changes invalidate layout before a resize
        // clock starts. Sample the settled composer, not its preceding frame.
        Window.Activate();
        await WaitForLikedLayoutAsync(()=>Window.IsActive);
        await WaitForLoginFrameAsync();
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.Columns.Animating && !chats.Composer.Card.IsMeasureDirty && !chats.Composer.Card.IsArrangeDirty);
        var height = chats.Composer.Card.ActualHeight; var bottom = chats.Composer.Card.Bounds.Bottom; var sendY = SettingsCenter(chats.Composer.SendButton).Y;
        var opening = new List<(double Height,double Reply,double Bottom,double Send)>();
        void SampleOpening() => opening.Add((chats.Composer.Card.ActualHeight,chats.Composer.Layout.ReplyHeight,chats.Composer.Card.Bounds.Bottom,SettingsCenter(chats.Composer.SendButton).Y));
        Window.FrameRendered += SampleOpening;
        chats.Composer.ReplyTo(target);
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Layout.ReplyHeight > 47.9);
        Window.FrameRendered -= SampleOpening;
        var integrated = false; VisualTree.Visit(chats.Composer.Card,element => { if (ReferenceEquals(element,chats.Composer.ReplyBar)) integrated = true; });
        if (!integrated || Math.Abs(chats.Composer.Card.ActualHeight-height-48)>1/Window.DpiScale || chats.Composer.ReplyQuote.Title.Length == 0 || chats.Composer.ReplyQuote.Preview != chats.ChatReplyPreview(target,90))
            throw new InvalidOperationException("The reply is not a compact two-line quote inside the composer.");
        if (!opening.Any(s => s.Reply is > 1 and < 47) || opening.Any(s => Math.Abs(s.Bottom-bottom)>1/Window.DpiScale || Math.Abs(s.Send-sendY)>1/Window.DpiScale))
            throw new InvalidOperationException($"Reply expansion snapped or moved the composer bottom/send button: baseline={bottom:F2}/{sendY:F2}; frames="+
                string.Join(";",opening.Select(s=>$"{s.Reply:F2}/{s.Bottom:F2}/{s.Send:F2}")));
        if (chats.ChatRows.Any(row => row.Root.FindVisualRoot() == Window && row.Root.Bounds.Bottom > chats.chatViewport.Bounds.Y && row.Root.Bounds.Y < chats.chatViewport.Bounds.Bottom && row.Root.ActualHeight > 0 &&
            (!row.Bound || row.Message == null || row.Body.Text.Length == 0 || row.Body.ActualWidth < 1)))
            throw new InvalidOperationException("Returning from saved messages left cleared message containers behind the reply composer.");
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-composer");
        var closing = new List<double>(); void SampleClosing() => closing.Add(chats.Composer.Layout.ReplyHeight);
        Window.FrameRendered += SampleClosing;
        RouteWaveformClick(SettingsCenter(chats.Composer.ReplyCancel));
        try { await WaitForLikedLayoutAsync(() => chats.Composer.Reply == null && !chats.Composer.Surface.IsResizing && !chats.Composer.ReplyBar.IsVisible); }
        catch (Exception error)
        {
            Console.Error.WriteLine($"REPLY_CLOSE_STATE reply={chats.Composer.Reply != null} resizing={chats.Composer.Surface.IsResizing} visible={chats.Composer.ReplyBar.IsVisible} height={chats.Composer.Layout.ReplyHeight} composer={chats.Composer.Card.Bounds} button={chats.Composer.ReplyCancel.Bounds} hit={Window.HitTest(SettingsCenter(chats.Composer.ReplyCancel))?.GetType().Name}: {error.Message}");
            throw;
        }
        Window.FrameRendered -= SampleClosing;
        // Compare device pixels: at 110 DPI a one-pixel difference expressed
        // in DIPs can exceed 96/110 by a few floating-point ulps.
        if (!closing.Any(h => h is > 1 and < 47) || Math.Round(Math.Abs(chats.Composer.Card.ActualHeight-height)*Window.DpiScale, 9)>1)
            throw new InvalidOperationException($"Reply cancellation discarded its content before the collapse animation: height={height}->{chats.Composer.Card.ActualHeight}, frames={string.Join(',', closing.Select(h => h.ToString("F2")))}.");

        // A known media preview belongs in the same quote. No media download or
        // real transport is involved, and the fixture never enters the timeline.
        var photo = new ChatMessage("reply-photo-fixture",90,new ChatMediaReference('c',"quote",new byte[16]).Code,DateTimeOffset.UtcNow);
        var thumbnail = ImageSource.FromBgraPixels(2,2,[40,130,240,255,50,140,230,255,60,150,220,255,70,160,210,255],hasAlpha:false);
        var key = ChatMediaCache.Key(photo,90); var favorites = chats.Data.Workspace.Favorites;
        chats.Attachments.Cache.Summaries[key] = new("Фото",thumbnail,new Size(2,2),"Смотри это фото");
        chats.Data.Workspace = chats.Data.Workspace with { Favorites = [..favorites,new(90,photo,DateTimeOffset.UtcNow)] };
        try
        {
            chats.Composer.ReplyTo(photo);
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Layout.ReplyHeight > 47.9 && chats.Composer.ReplyQuote.HasThumbnail);
            if (!chats.Composer.ReplyQuote.Title.Contains(transportName()) || chats.Composer.ReplyQuote.Preview != "Смотри это фото")
                throw new InvalidOperationException("Reply media quote lost its author, caption or thumbnail.");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-photo-composer");
        }
        finally
        {
            chats.Data.Workspace = chats.Data.Workspace with { Favorites = favorites }; chats.Attachments.Cache.Summaries.Remove(key);
            chats.Composer.Reply = null; chats.Composer.RefreshReply(); chats.Composer.SaveDraft();
        }
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && !chats.Composer.ReplyBar.IsVisible);

        // An unavailable original keeps its saved preview, rather than claiming
        // deletion or exposing the protocol envelope to the user.
        chats.Composer.Reply = new(90,"reply-not-cached","Сохранённое превью"); chats.Composer.RefreshReply();
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing);
        if (chats.Composer.ReplyQuote.Preview != "Сохранённое превью") throw new InvalidOperationException("Missing reply original lost its stored preview.");
        chats.Composer.ReplyTo(target);
        await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.ReplyQuote.Preview == chats.ChatReplyPreview(target,90));
        string transportName() => chats.Data.Conversations.First(c => c.Recipient.Id == 90).Recipient.Username;
    }
}
