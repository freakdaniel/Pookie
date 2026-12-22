using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;
using System.Collections.ObjectModel;

namespace Pookie.App;

/// <summary>Presents the conversation list, unread badge and sharing updates for one account.</summary>
internal sealed class ChatInboxController(ChatPageContext app, ChatPageShell shell, ChatPageLibrary catalog,
    ChatDataController Data, ChatMusicController Music, ChatComposerController Composer,
    ChatSearchController search, ChatMediaController media, ObservableCollection<ChatConversation> items) : IDisposable
{
    internal readonly ObservableCollection<ChatConversation> Items = items;
    internal ChatInboxView View = null!;
    internal ItemsControl Control = null!;
    internal ChatLoadingView Loading = null!;

    internal FrameworkElement Build()
    {
        View = new(ChatBubbleRow.ChatAccent, TextAppearance.MutedIcon, DescribeInboxRow,
            recipient => app.Run(() => Data.SelectAsync(recipient)), TogglePin, LoadInboxAvatar);
        Control = View.CreateList(Items);
        Loading = new(Control, inbox: true);
        return search.BuildSidebar(Loading.Root, View.CreateList(Items));
    }

    internal ChatHeaderView Header = null!;

    internal FrameworkElement BuildHeader()
    {
        Header = new(() => { if (app.Page.Value != Page.Chats) app.Run(() => app.Pages.OpenAsync(Page.Chats)); }, shell.NavInk, shell.NavHover);
        app.Page.Changed += RefreshHeader;
        app.SignedIn.Changed += RefreshBadge;
        RefreshHeader();
        RefreshBadge();
        return Header.Button;
    }

    private void RefreshHeader() => Header.Button.SetSelected(app.Page.Value == Page.Chats);

    internal void RefreshBadge() => Header?.UpdateBadge(app.SignedIn.Value ? Data.Unread.TotalBadge : "");

    private void LoadInboxAvatar(string? url, Action<ImageSource> apply)
    {
        var session = app.Api.Session;
        app.Run(async () =>
        {
            var source = await catalog.Artwork.SharedArtworkAsync(url);
            if (!app.Disposed() && app.Api.Session == session && source != null) apply(source);
        });
    }

    internal void TogglePin(long peer)
    {
        var pins = Data.Workspace.Pins;
        Data.Workspace = Data.Workspace with
        {
            Pins = pins.Contains(peer) ? pins.Where(p => p != peer).ToArray() : pins.Append(peer).ToArray()
        };
        Data.SaveWorkspace();
        Render();
    }

    internal void Render()
    {
        RefreshBadge();
        search.RefreshSidebar();
        if (search.Filtering) return;
        var visible = Data.Inbox.Ordered(Data.Workspace.Pins);
        ChatPageItems.Apply(Items, visible, c => c.Id);
        search.More.IsVisible = Data.ListCursor != null;
        View.Refresh();
    }

    internal void Pause()
    {
        search.Pause();
        Loading.Pause();
    }

    internal void HidePagination() => search.More.IsVisible = false;

    private InboxPreview DescribeInboxRow(ChatConversation conversation)
    {
        var peer = conversation.Recipient.Id;
        var local = Data.Outgoing.GetValueOrDefault(peer);
        var last = local?.Message ?? conversation.LastMessage;
        return new(Data.Workspace.Pins.Contains(peer), Data.Recipient?.Id == peer,
            Data.Unread.Badge(peer), last?.SentAt, last?.SenderId == app.User()?.Id, local?.State, InboxMessage(peer, last, local));
    }

    private InboxContent InboxMessage(long peer, ChatMessage? last, ChatOutgoingItem? local)
    {
        if (local == null && Data.Drafts.GetValueOrDefault(peer) is { Length: > 0 } draft)
            return new(UiText.Compose($"{UiText.Get("chats.draft.prefix")}{ChatPresentation.MessagePreview(draft)}"), Accent: true);
        if (last == null) return new(UiText.Get("chats.actions.startConversation"));
        if (ChatProtocol.Project(last, Data.AccountId, peer) is { EventId: not null } projection)
            return new(ChatPresentation.MessagePreview(projection.Text));
        if (ChatMediaReference.Parse(last.Body) != null || local?.HasMedia == true)
        {
            var summary = media.Cache.SummaryFor(last, peer);
            var caption = ChatPresentation.Preview(local?.Draft ?? summary?.Caption ?? "");
            if (ChatMediaReference.Parse(caption) != null) caption = "";
            var files = summary?.Files ?? local?.Files.Select(path =>
                new MediaFile(Path.GetFileName(path), ChatAttachmentDraft.MediaType(path), 0, local.Documents.Contains(path))).ToArray();
            var document = files?.Any(f => f.AsFile || !f.Type.StartsWith("image/", StringComparison.Ordinal) &&
                !f.Type.StartsWith("video/", StringComparison.Ordinal)) == true;
            var music = document && files!.All(f => !f.AsFile && f.Type.StartsWith("audio/", StringComparison.Ordinal));
            var label = summary?.Label ?? (local?.Gif != null ? "GIF" :
                local?.Files.FirstOrDefault() is { } path && ChatAttachmentDraft.MediaType(path).StartsWith("image/", StringComparison.Ordinal)
                    ? UiText.Get("chats.media.photo") : UiText.Get("chats.attachment.label"));
            if (summary == null && local == null) media.QueuePreview(last, peer);
            return new(caption.Length > 0 ? caption : label, caption.Length == 0,
                document ? null : summary?.Thumbnail ?? local?.Thumbnail, document ? music ? "music-notes" : "file" : null);
        }
        return Music.Preview(last.Body);
    }

    internal ShareMessageSender CreateShareSender() => new(app.Api, Data.Inbox, new(
        EnsureAccountAsync: Data.EnsureAccountAsync, AccountToken: () => Data.AccountLifetime?.Token,
        Store: () => Data.LocalStore, SaveDrafts: () => app.Settings().ChatSaveDrafts,
        Peer: () => Data.Recipient?.Id, Messages: () => Data.Messages,
        RefreshComposer: Composer.Refresh, CacheMusic: Music.Remember, SaveState: Data.SaveState,
        Confirmed: OnShareMessageConfirmed));

    private void OnShareMessageConfirmed(long recipient)
    {
        Data.SaveState();
        Render();
        if (Data.Recipient?.Id != recipient) return;
        Data.ThreadRefreshRequested = true;
        if (app.Page.Value == Page.Chats) app.Run(() => Data.RefreshThreadAsync());
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        app.Page.Changed -= RefreshHeader;
        app.SignedIn.Changed -= RefreshBadge;
        Loading.Dispose();
    }
}
