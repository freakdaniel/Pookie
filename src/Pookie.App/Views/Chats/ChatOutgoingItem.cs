using Pookie.SoundCloud;
using Aprillz.MewUI;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed class ChatOutgoingItem(ChatMessage message, string draft, string[] files, KlipyGif? gif)
{
    internal ChatMessage Message = message;
    internal string Draft = draft;
    internal string[] Files = files;
    internal KlipyGif? Gif = gif;
    internal ChatDelivery State = ChatDelivery.Sending;
    internal string? Error;
    internal IImageSource? Thumbnail;
    internal Size? ImageSize;
    internal HashSet<string> BeforeSendIds = [];
    internal DateTimeOffset DisplayOrder;
    internal bool HasMedia => Files.Length > 0 || Gif != null || ChatMediaReference.Parse(Message.Body) != null;
    internal HashSet<string> Documents = [];
}
