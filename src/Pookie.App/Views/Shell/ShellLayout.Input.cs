using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class ShellLayout
{

    internal DispatcherTimer? ClipboardTimer { get; private set; }

    internal LinuxSearchInput? SearchInput { get; private set; }

    internal void InitializeSearchInput()
    {
        if (!OperatingSystem.IsLinux()) return;
        Ui.ShellControls.NativeClipboard = GtkClipboardService.TryCreate();
        Ui.ShellControls.WindowClipboard = new(Ui.Runtime.Window, Ui.ShellControls.NativeClipboard);
        TopSearchInput.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.DialogsView.ShareDialog.Clipboard = Ui.ShellControls.WindowClipboard;
        Ui.Likes.LikedFilter.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.Track.Details.DescriptionText.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.Profiles.UserDescription.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.Profiles.UserSidebarBiography.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.GetChatPage().Composer.Input.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.GetChatPage().Search.Field.ClipboardService = Ui.ShellControls.WindowClipboard;
        Ui.GetChatPage().Emoji.Search.ClipboardService = Ui.ShellControls.WindowClipboard;
        foreach (var field in new TextBox[] { TopSearchInput, Ui.Likes.LikedFilter, Ui.Pages.Studio.Search.Field, Ui.GetChatPage().Search.Field, Ui.GetChatPage().Emoji.Search, Ui.GetChatPage().Search.MessageSearch, Ui.GetChatPage().Music.Search })
        {
            field.ClipboardService = Ui.ShellControls.WindowClipboard;
            field.Commands.Unregister(StandardCommands.Paste);
            field.Commands.Register(StandardCommands.Paste, () => Ui.Runtime.Run(() => PasteTextAsync(field)), () => field.IsEffectivelyEnabled && !field.IsReadOnly);
        }
        ClipboardTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(20));
        ClipboardTimer.Tick += () => { if (Ui.ShellControls.NativeClipboard != null) GtkClipboardService.Pump(); Ui.ShellControls.WindowClipboard?.Pump(); };
        SearchInput = new(Ui.Runtime.Window, TopSearchInput, Ui.Likes.LikedFilter, Ui.Pages.Studio.Search.Field, Ui.GetChatPage().Composer.Input, Ui.GetChatPage().Search.Field, Ui.GetChatPage().Emoji.Search);
    }

    private async Task PasteTextAsync(TextBox field)
    {
        if (Ui.ShellControls.WindowClipboard == null || !field.IsFocused || field.IsReadOnly) return;
        var text = field.Text; var start = field.SelectionStart; var length = field.SelectionLength;
        var value = await Ui.ShellControls.WindowClipboard.ReadTextAsync(Ui.Runtime.Lifetime.Token);
        if (Ui.Runtime.IsDisposed || !field.IsFocused || field.IsReadOnly || !field.IsEffectivelyEnabled || field.Text != text || field.SelectionStart != start || field.SelectionLength != length || value == null) return;
        field.ReplaceSelection(value);
    }
}
