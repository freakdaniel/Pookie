using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using System.Collections.ObjectModel;

namespace Pookie.App;

internal sealed class ChatMessageItem(ChatMessage message)
{
    internal readonly string Key = message.Id;
    internal ChatMessage Message = message;
    internal string Id => Message.Id;
    internal string Body => Message.Body;
    internal DateTimeOffset SentAt => Message.SentAt;
}

/// <summary>Owns the virtualized message rows and preserves their identities between page updates.</summary>
internal sealed class ChatMessageList : IDisposable
{
    internal readonly ObservableCollection<ChatMessageItem> Items = [];
    internal ItemsControl Control = null!;
    internal ChatViewport Viewport = null!;
    internal TextBlock FloatingDateText = null!;
    internal GlassCard FloatingDate = null!;
    internal ChatDateLayer DateLayer = null!;
    internal ChatLoadingView Loading = null!;
    internal bool Dirty = true;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Border, ChatBubbleRow> rows = new();
    internal IEnumerable<ChatBubbleRow> Rows => rows.Select(pair => pair.Value);

    internal FrameworkElement Build(ChatBubbleBindings bubbles, Func<double> gutter,
        ChatScrollCoordinator scroll, ChatSearchController search, ChatComposerController composer)
    {
        Control = new ItemsControl().Items(Array.Empty<ChatMessageItem>(), m => m.Key).ItemsLayout(new RowsLayout())
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 0, 0));
        Control.MouseWheel += _ => scroll.BeginUserScroll();
        Control.ItemTemplate = Template(bubbles, gutter);
        Control.ItemsSource = ItemsView.Create(Items, m => m.Body, m => m.Key);
        FloatingDateText = new TextBlock().FontSize(12).SemiBold();
        FloatingDate = new GlassCard { HoverEnabled = false, ShadowEnabled = false }.Background(Color.FromArgb(222, 48, 51, 56)).CornerRadius(14).Padding(12, 5)
            .Child(FloatingDateText).CenterHorizontal().IsVisible(false);
        FloatingDate.VerticalAlignment = VerticalAlignment.Top; FloatingDate.IsHitTestVisible = false;
        DateLayer = new(FloatingDate);
        Viewport = new ChatViewport(Control, PopupAppearance.AppBackground).Initialize();
        Viewport.SynchronizeScroll = scroll.Synchronize;
        Viewport.Restoring = () => scroll.State.Restoring;
        Viewport.ComposerResizing = () => composer.Surface is { IsResizing: true };
        Loading = new(new Grid().Columns("*").Rows("*").Children(Viewport, DateLayer), inbox: false);
        Control.MouseDown += _ => search.CollapseResults();
        return Loading.Root;
    }

    private DelegateTemplate<ChatMessageItem> Template(ChatBubbleBindings bubbles, Func<double> gutter) => new DelegateTemplate<ChatMessageItem>(context =>
    {
        var row = new ChatBubbleRow(bubbles);
        rows.Add(row.Root, row);
        context.Register("row", row.Root);
        return new ChatMessageColumn(row.Root, gutter).Initialize();
    }, (_, message, _, context) =>
    {
        var row = Row(context);
        row.Bind(message.Message);
        row.ItemKey = message.Key;
    }, (_, _, _, context) =>
    {
        Row(context).Bound = false;
        Dirty = true;
    });

    private ChatBubbleRow Row(TemplateContext context) => rows.TryGetValue(context.Get<Border>("row"), out var row) ? row : throw new InvalidOperationException("Missing chat row.");
    internal readonly HashSet<string> Entrances = [];

    internal ChatMessageItem[] Apply(IEnumerable<ChatMessage> messages)
    {
        var current = Items.ToDictionary(item => item.Id);
        var desired = messages.Select(message =>
        {
            if (!current.TryGetValue(message.Id, out var item)) return new ChatMessageItem(message);
            item.Message = message;
            return item;
        }).ToArray();
        ChatPageItems.Apply(Items, desired, item => item.Key);
        return desired;
    }

    internal void Confirm(string pendingId, ChatMessage confirmed)
    {
        // Keep the pending row key so the virtualized list reuses its container.
        var slot = IndexOf(pendingId);
        if (slot >= 0) Items[slot].Message = confirmed;
        Entrances.Remove(confirmed.Id);
    }

    internal int IndexOf(string id)
    {
        for (var index = 0; index < Items.Count; index++)
            if (Items[index].Id == id) return index;
        return -1;
    }

    internal bool StartsDay(ChatMessage message)
    {
        var index = IndexOf(message.Id);
        return index <= 0 || Items[index - 1].SentAt.ToLocalTime().Date != message.SentAt.ToLocalTime().Date;
    }

    internal (bool Previous, bool Next) Group(ChatMessage message)
    {
        var index = IndexOf(message.Id);
        static bool Connected(ChatMessage a, ChatMessage b) => a.SenderId == b.SenderId &&
            a.SentAt.ToLocalTime().Date == b.SentAt.ToLocalTime().Date && Math.Abs((b.SentAt - a.SentAt).TotalSeconds) <= 120;
        return (index > 0 && Connected(Items[index - 1].Message, message), index >= 0 && index + 1 < Items.Count && Connected(message, Items[index + 1].Message));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var row in Rows) row.Dispose();
        Loading?.Dispose();
    }
}
