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
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && !_chat.Page.Columns.Animating && !_chat.Page.Composer.Card.IsMeasureDirty && !_chat.Page.Composer.Card.IsArrangeDirty);
        var height = _chat.Page.Composer.Card.ActualHeight; var bottom = _chat.Page.Composer.Card.Bounds.Bottom; var sendY = SettingsCenter(_chat.Page.Composer.SendButton).Y;
        var opening = new List<(double Height,double Reply,double Bottom,double Send)>();
        void SampleOpening() => opening.Add((_chat.Page.Composer.Card.ActualHeight,_chat.Page.Composer.Layout.ReplyHeight,_chat.Page.Composer.Card.Bounds.Bottom,SettingsCenter(_chat.Page.Composer.SendButton).Y));
        Window.FrameRendered += SampleOpening;
        _chat.Page.Composer.ReplyTo(target);
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Layout.ReplyHeight > 47.9);
        Window.FrameRendered -= SampleOpening;
        var integrated = false; VisualTree.Visit(_chat.Page.Composer.Card,element => { if (ReferenceEquals(element,_chat.Page.Composer.ReplyBar)) integrated = true; });
        if (!integrated || Math.Abs(_chat.Page.Composer.Card.ActualHeight-height-48)>1/Window.DpiScale || _chat.Page.Composer.ReplyQuote.Title.Length == 0 || _chat.Page.Composer.ReplyQuote.Preview != _chat.Page.Quotes.Preview(target,90))
            throw new InvalidOperationException("The reply is not a compact two-line quote inside the composer.");
        if (!opening.Any(s => s.Reply is > 1 and < 47) || opening.Any(s => Math.Abs(s.Bottom-bottom)>1/Window.DpiScale || Math.Abs(s.Send-sendY)>1/Window.DpiScale))
            throw new InvalidOperationException($"Reply expansion snapped or moved the composer bottom/send button: baseline={bottom:F2}/{sendY:F2}; frames="+
                string.Join(";",opening.Select(s=>$"{s.Reply:F2}/{s.Bottom:F2}/{s.Send:F2}")));
        if (_chat.Page.Messages.Rows.Any(row => row.Root.FindVisualRoot() == Window && row.Root.Bounds.Bottom > _chat.Page.Messages.Viewport.Bounds.Y && row.Root.Bounds.Y < _chat.Page.Messages.Viewport.Bounds.Bottom && row.Root.ActualHeight > 0 &&
            (!row.Bound || row.Message == null || row.Body.Text.Length == 0 || row.Body.ActualWidth < 1)))
            throw new InvalidOperationException("Returning from saved messages left cleared message containers behind the reply composer.");
        await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-composer");
        var closing = new List<double>(); void SampleClosing() => closing.Add(_chat.Page.Composer.Layout.ReplyHeight);
        Window.FrameRendered += SampleClosing;
        RouteWaveformClick(SettingsCenter(_chat.Page.Composer.ReplyCancel));
        try { await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Reply == null && !_chat.Page.Composer.Surface.IsResizing && !_chat.Page.Composer.ReplyBar.IsVisible); }
        catch (Exception error)
        {
            Console.Error.WriteLine($"REPLY_CLOSE_STATE reply={_chat.Page.Composer.Reply != null} resizing={_chat.Page.Composer.Surface.IsResizing} visible={_chat.Page.Composer.ReplyBar.IsVisible} height={_chat.Page.Composer.Layout.ReplyHeight} composer={_chat.Page.Composer.Card.Bounds} button={_chat.Page.Composer.ReplyCancel.Bounds} hit={Window.HitTest(SettingsCenter(_chat.Page.Composer.ReplyCancel))?.GetType().Name}: {error.Message}");
            throw;
        }
        Window.FrameRendered -= SampleClosing;
        // Compare device pixels: at 110 DPI a one-pixel difference expressed
        // in DIPs can exceed 96/110 by a few floating-point ulps.
        if (!closing.Any(h => h is > 1 and < 47) || Math.Round(Math.Abs(_chat.Page.Composer.Card.ActualHeight-height)*Window.DpiScale, 9)>1)
            throw new InvalidOperationException($"Reply cancellation discarded its content before the collapse animation: height={height}->{_chat.Page.Composer.Card.ActualHeight}, frames={string.Join(',', closing.Select(h => h.ToString("F2")))}.");

        // A known media preview belongs in the same quote. No media download or
        // real transport is involved, and the fixture never enters the timeline.
        var photo = new ChatMessage("reply-photo-fixture",90,new ChatMediaReference('c',"quote",new byte[16]).Code,DateTimeOffset.UtcNow);
        var thumbnail = ImageSource.FromBgraPixels(2,2,[40,130,240,255,50,140,230,255,60,150,220,255,70,160,210,255],hasAlpha:false);
        var key = ChatMediaCache.Key(photo,90); var favorites = _chat.Page.Data.Workspace.Favorites;
        _chat.Page.Attachments.Cache.Summaries[key] = new("Фото",thumbnail,new Size(2,2),"Смотри это фото");
        _chat.Page.Data.Workspace = _chat.Page.Data.Workspace with { Favorites = [..favorites,new(90,photo,DateTimeOffset.UtcNow)] };
        try
        {
            _chat.Page.Composer.ReplyTo(photo);
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Layout.ReplyHeight > 47.9 && _chat.Page.Composer.ReplyQuote.HasThumbnail);
            if (!_chat.Page.Composer.ReplyQuote.Title.Contains(transportName()) || _chat.Page.Composer.ReplyQuote.Preview != "Смотри это фото")
                throw new InvalidOperationException("Reply media quote lost its author, caption or thumbnail.");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chats-reply-photo-composer");
        }
        finally
        {
            _chat.Page.Data.Workspace = _chat.Page.Data.Workspace with { Favorites = favorites }; _chat.Page.Attachments.Cache.Summaries.Remove(key);
            _chat.Page.Composer.Reply = null; _chat.Page.Composer.RefreshReply(); _chat.Page.Composer.SaveDraft();
        }
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && !_chat.Page.Composer.ReplyBar.IsVisible);

        // An unavailable original keeps its saved preview, rather than claiming
        // deletion or exposing the protocol envelope to the user.
        _chat.Page.Composer.Reply = new(90,"reply-not-cached","Сохранённое превью"); _chat.Page.Composer.RefreshReply();
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing);
        if (_chat.Page.Composer.ReplyQuote.Preview != "Сохранённое превью") throw new InvalidOperationException("Missing reply original lost its stored preview.");
        _chat.Page.Composer.ReplyTo(target);
        await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.ReplyQuote.Preview == _chat.Page.Quotes.Preview(target,90));
        string transportName() => _chat.Page.Data.Conversations.First(c => c.Recipient.Id == 90).Recipient.Username;
    }
}
