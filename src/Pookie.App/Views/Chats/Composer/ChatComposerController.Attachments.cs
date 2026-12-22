using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Aprillz.MewUI.Platform;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed partial class ChatComposerController
{
    internal readonly ChatAttachmentDraft AttachmentDraft = new();
    internal ChatComposerSurface Surface = null!;
    internal bool Importing, ClipboardReading;
    internal Func<CancellationToken, Task<ChatClipboardData?>> ClipboardRead = token => ChatClipboard.ReadAsync(token);
    internal bool CanAttach() => !app.Disposed() && !Importing && !ClipboardReading && Input.IsEnabled && !Sending && Data.Recipient != null && !Data.Pending.ContainsKey(Data.Recipient.Id);
    internal void InitializeInput()
    {
        Input.Commands.Unregister(StandardCommands.Paste);
        Input.Commands.Register(StandardCommands.Paste, () => app.Run(PasteAsync), CanAttach);
        Card.AllowDrop = true;
        Card.DragEnter += UpdateChatDrag;
        Card.DragOver += UpdateChatDrag;
        Card.DragLeave += _ => SetDragging(false);
        Card.Drop += args =>
        {
            var files = ChatDropFiles(args.Data);
            var accepted = CanAttach() && files.Length > 0 && (args.AllowedEffects & DragDropEffects.Copy) != 0;
            args.Accepted = accepted; args.Handled = true; args.Effect = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            SetDragging(false);
            if (accepted) app.Run(() => AddFilesAsync(files));
        };
        Card.Transitions = [Transition.Create(Control.BackgroundProperty, 170)];
    }

    internal void RejectOutsideDrop(DragEventArgs args)
    {
        args.Accepted = false;
        args.Handled = true;
        args.Effect = DragDropEffects.None;
        SetDragging(false);
    }

    private static string[] ChatDropFiles(IDataObject data) => data.GetData(StandardDataFormats.StorageItems) is IEnumerable<string> paths ? paths.ToArray() :
        data.GetData("text/uri-list") is string uris ? ChatClipboard.FileUris(uris) : [];
    private void UpdateChatDrag(DragEventArgs args)
    {
        var accept = CanAttach() && (args.AllowedEffects & DragDropEffects.Copy) != 0 &&
            (args.Data.Contains(StandardDataFormats.StorageItems) || args.Data.Contains("text/uri-list"));
        args.Accepted = accept; args.Effect = accept ? DragDropEffects.Copy : DragDropEffects.None;
        SetDragging(accept);
    }

    internal void SetDragging(bool value) { if (value) CloseAttachMenu(true); Surface.SetDragging(value); RefreshSurface(); }
    internal void RefreshSurface()
    {
        if (Surface == null) return;
        Card.Background = Surface.Dragging ? Color.FromRgb(42, 42, 47) : PopupAppearance.Surface;
        Card.SetEmphasized(Surface.Dragging || Input.IsFocused);
    }

    internal void PruneStaging() => AttachmentDraft.Staging.Keep(AttachmentDraft.Files.Concat(Data.Outgoing.Values
        .Where(o => o.State != ChatDelivery.Sent).SelectMany(o => o.Files)));

    internal async Task PasteAsync()
    {
        if (!CanAttach()) return;
        var account = app.User()?.Id; var recipient = Data.Recipient?.Id; var revision = Data.Revision; var generation = AttachmentDraft.Generation;
        // Probing a clipboard is not a file import. Keep the composer controls
        // visually stable until actual files have been found.
        ClipboardReading = true;
        try
        {
            var data = await ClipboardRead(Data.ReadToken());
            if (app.Disposed() || app.User()?.Id != account || Data.Recipient?.Id != recipient || revision != Data.Revision || generation != AttachmentDraft.Generation) return;
            if (data == null)
            {
                var clipboard = Input.ClipboardService ?? shell.Clipboard();
                if (clipboard is not LinuxWindowClipboard linuxClipboard) { MusicEditor?.Paste(); return; }
                var before = Input.Text; var start = Input.SelectionStart; var length = Input.SelectionLength;
                var focused = app.Window().FocusManager.FocusedElement;
                var text = await linuxClipboard.ReadTextAsync(Data.ReadToken());
                if (!app.Disposed() && Data.Recipient?.Id == recipient && revision == Data.Revision && generation == AttachmentDraft.Generation &&
                    ReferenceEquals(app.Window().FocusManager.FocusedElement, focused) && Input.Text == before && Input.SelectionStart == start && Input.SelectionLength == length && text != null) MusicEditor?.PasteText(text);
                return;
            }
            Importing = true; Refresh();
            var files = data.Files;
            if (data.Image != null) files = [AttachmentDraft.Staging.AddImage(data.Image, data.Extension)];
            await AddChatFilesCoreAsync(files, revision, generation);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { if (!app.Disposed() && Data.Recipient?.Id == recipient && revision == Data.Revision) ThreadStatus.Value = error.Message; }
        finally { ClipboardReading = Importing = false; PruneStaging(); if (!app.Disposed()) Refresh(); }
    }

    internal async Task AddFilesAsync(string[] files, bool asDocuments = false)
    {
        if (!CanAttach()) return;
        var revision = Data.Revision; var generation = AttachmentDraft.Generation;
        Importing = true; Refresh();
        try { await AddChatFilesCoreAsync(files, revision, generation, asDocuments); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { if (!app.Disposed() && revision == Data.Revision) ThreadStatus.Value = error.Message; }
        finally { Importing = false; PruneStaging(); if (!app.Disposed()) Refresh(); }
    }

    private async Task AddChatFilesCoreAsync(string[] files, long revision, int generation, bool asDocuments = false)
    {
        var combined = await AttachmentDraft.ValidateAsync(files);
        if (app.Disposed() || revision != Data.Revision || generation != AttachmentDraft.Generation || Data.Recipient == null || !Input.IsEnabled) return;
        AttachmentDraft.Select(combined, files, asDocuments);
        ThreadStatus.Value = "";
        UpdateAttachments(); Input.Focus();
    }

    internal FloatingMenuLayer AttachMenu = null!;
    internal GlassCard AttachMenuPanel = null!;
    internal bool FilePickerOpen;
    private FloatingMenuHover AttachInteraction = null!;
    internal FrameworkElement BuildAttachMenu()
    {
        InitializeChatAttachMenu(); return AttachMenu;
    }

    private void InitializeChatAttachMenu()
    {
        Button Choice(string icon, string text, Action action)
        {
            return ShellMenus.Choice(icon, text, () => { CloseAttachMenu(true); action(); });
        }
        AttachMenuPanel = FloatingMenuLayer.CreateCard(new StackPanel().Vertical().Children(
                Choice("music-notes", UiText.Get("share.item.trackOrPlaylist"), () => app.Run(ui.OpenMusicPicker)),
                Choice("file", UiText.Get("chats.attachment.document"), () => app.Run(() => PickChatFilesAsync(documents: true))),
                Choice("image", UiText.Get("chats.attachments.photoOrVideo"), () => app.Run(() => PickChatFilesAsync(mediaOnly: true)))), 238).Background(PopupAppearance.Surface);
        AttachMenu = new FloatingMenuLayer(Card, AttachMenuPanel, gap: 11).Initialize();
        AttachInteraction = new FloatingMenuHover(AttachButton, AttachMenuPanel, ShowAttachMenu, () => CloseAttachMenu());
        AttachButton.OnKeyDown(e => { if (e.Key is Key.Up or Key.Down) { e.Handled = true; ShowAttachMenu(); } });
    }

    internal void ShowAttachMenu()
    {
        if (!CanAttach() || FilePickerOpen || !app.Window().IsActive) return;
        ui.CloseGifs();
        ui.CloseMessageMenu();
        shell.Menus.CloseAll();
        AttachMenu.Show();
    }

    internal void CloseAttachMenu(bool immediate = false)
    { AttachInteraction?.Stop(); AttachMenu?.Close(immediate); }

    internal void AttachGif(KlipyGif gif)
    {
        AttachmentDraft.Gif = gif;
        AttachmentDraft.Files = [];
        UpdateAttachments();
        ui.CloseGifs();
        Input.Focus();
    }

    internal void RemoveGif()
    {
        if (AttachmentDraft.Gif == null) return;
        AttachmentDraft.Gif = null;
        UpdateAttachments();
    }

    private async Task PickChatFilesAsync(bool documents = false, bool mediaOnly = false)
    {
        if (Data.Recipient is not { } target || !CanAttach() || FilePickerOpen) return;
        var recipient = target.Id; var account = app.User()?.Id; var generation = AttachmentDraft.Generation;
        CloseAttachMenu(true); FilePickerOpen = true;
        string[]? files;
        try
        {
            files = await FileDialog.OpenFilesAsync(new OpenFileDialogOptions
            {
                Owner = app.Window(),
                Title = mediaOnly ? UiText.Get("chats.attachments.photoOrVideo") : UiText.Get("chats.attachments.attachFiles"),
                Multiselect = true,
                Filters = mediaOnly ? [new FileFilter(UiText.Get("chats.attachments.photoAndVideo"), "*.jpg", "*.jpeg", "*.png", "*.gif", "*.webp", "*.mp4", "*.webm", "*.mov", "*.mkv", "*.avi")] : []
            }, app.Lifetime);
        }
        finally { FilePickerOpen = false; AttachInteraction.Stop(); }
        if (app.Disposed() || Data.Recipient?.Id != recipient || app.User()?.Id != account || generation != AttachmentDraft.Generation || files == null || files.Length == 0) return;
        await AddFilesAsync(files, documents);
    }

    internal void ClearAttachments()
    {
        AttachmentDraft.Clear();
        PruneStaging();
        if (AttachmentStrip == null) return;
        UpdateAttachments();
    }

    internal void UpdateAttachments()
    {
        AttachmentDraft.Documents.IntersectWith(AttachmentDraft.Files);
        PruneStaging();
        AttachmentStrip.IsVisible = Voice.Draft == null && (AttachmentDraft.Files.Length > 0 || AttachmentDraft.Gif != null);
        AttachmentLabel.Text = AttachmentDraft.Gif != null ? "GIF" : string.Join(", ", AttachmentDraft.Files.Select(Path.GetFileName));
        AttachmentPreview.Source = null;
        app.Run(() => AttachmentDraft.PreviewAsync(ui.Klipy(), source => AttachmentPreview.Source = source, app.Lifetime));
        Refresh();
    }
}
