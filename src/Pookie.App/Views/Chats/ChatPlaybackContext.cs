using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Shared session and audio focus for playback in a chat.</summary>
internal sealed record ChatPlaybackContext(ChatMediaSession Session, ChatMediaLifetime Resources,
    ChatMediaController Attachments, Func<bool> Closing, Func<MultiLineTextBox> Input,
    Func<IEnumerable<ChatBubbleRow>> Rows, ObservableValue<string> Status,
    Func<Task> SuspendMusic, Action RestoreMusic);
