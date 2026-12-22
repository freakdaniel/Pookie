using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatInfoController
{
    internal sealed record PreviewBinding(ChatLibraryPreview Tile, ChatMessage Message, long Peer, int Index, StackPanel Library, long Revision, long Account);
    internal readonly List<PreviewBinding> Previews = [];
    internal int ActivePreviews;
    internal void ClearPreviews()
    {
        foreach (var entry in Previews) entry.Tile.Stop();
        Previews.Clear();
    }

    private FrameworkElement CreatePreview(ChatMessage message, long peer, int index, ImageSource? source, string name, StackPanel library)
    {
        var preview = new ChatLibraryPreview();
        var binding = new PreviewBinding(preview, message, peer, index, library, Data.Revision, Data.AccountId);
        Previews.Add(binding);
        if (source != null) preview.Show(source);
        else if (!Attachments.AllowsAutomatic(message)) preview.Defer();
        var button = TrackButtons.Action(new Border().CornerRadius(8).ClipToBounds().Background(TrackButtons.TonalSurface).BorderThickness(0).Padding(0).Child(preview),
            () =>
            {
                if (preview.Ready) app.Run(() => ui.Jump(peer, message.Id));
                else if (!preview.Loading) { preview.Retry(); QueuePreviews(); }
            }, TrackButtons.Text, 94).Padding(0).CornerRadius(8).Hint(name);
        ((FrameworkElement)button.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private bool IsCurrent(PreviewBinding entry) => !app.Disposed() && app.Page.Value == Page.Chats && Columns.DetailsOpen &&
        entry.Account == Data.AccountId && entry.Revision == Data.Revision && Data.Recipient?.Id == entry.Peer && Library == entry.Library && Previews.Contains(entry);
    internal void QueuePreviews()
    {
        if (app.Disposed() || !shell.Workspace().IsVisible || app.Window().WindowState == WindowState.Minimized || Previews.Count == 0 || ActivePreviews >= 2 || Scroll == null || !Columns.DetailsOpen || MediaTransition is { Animating: true }) return;
        foreach (var entry in Previews.ToArray())
        {
            if (ActivePreviews >= 2) break;
            if (!entry.Tile.Waiting || !IsCurrent(entry) || entry.Tile.ActualHeight <= 0 ||
                entry.Tile.Bounds.Bottom <= Scroll.Bounds.Y || entry.Tile.Bounds.Y >= Scroll.Bounds.Bottom) continue;
            entry.Tile.Start(); ActivePreviews++;
            app.Run(() => LoadPreviewAsync(entry));
        }
    }

    private async Task LoadPreviewAsync(PreviewBinding entry)
    {
        try
        {
            var loaded = await Attachments.EnsureAsync(entry.Message, entry.Peer, automatic: !entry.Tile.Manual);
            if (!IsCurrent(entry)) return;
            if (loaded && entry.Index < 0 && ActiveTab is { } kind)
            { await RenderAsync(kind); return; }
            var source = Attachments.Cache.Photo(ChatMediaCache.Key(entry.Message, entry.Peer), entry.Index)?.Source ?? Attachments.Cache.SummaryFor(entry.Message, entry.Peer)?.Photos?.ElementAtOrDefault(entry.Index)?.Source;
            if (source != null) entry.Tile.Show(source); else if (!entry.Tile.Ready) entry.Tile.Fail();
        }
        catch (OperationCanceledException) { }
        catch { if (IsCurrent(entry) && !entry.Tile.Ready) entry.Tile.Fail(); }
        finally { ActivePreviews--; QueuePreviews(); }
    }

    internal void RefreshPreviews(string cacheId)
    {
        foreach (var entry in Previews.Where(e => e.Index >= 0 && ChatMediaCache.Key(e.Message, e.Peer) == cacheId).ToArray())
            if (IsCurrent(entry) && Attachments.Cache.SummaryFor(entry.Message, entry.Peer)?.Photos?.ElementAtOrDefault(entry.Index)?.Source is { } source) entry.Tile.Show(source);
    }
}
