using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum LoadingRowStyle
{
    /// <summary>Individual card</summary>
    Card,
    /// <summary>Row of cards</summary>
    CardRow,
    /// <summary>Track with waveform</summary>
    Waveform,
    /// <summary>Compact track list</summary>
    Compact
}
internal sealed record LoadingSlot(int Index);

// Keep one notifying source for the lifetime of a page. Replacing ItemsSource on every
// response discards measured row heights and the virtual presenter's scroll anchor.
internal sealed class PaginationItems
{
    private readonly PageCollection items = [];
    private object[] data = [];
    private int loadingCount;
    private readonly Func<object, object, bool> equal;
    private readonly Func<object, object> key;
    /// <summary>Items exposed to the control, including any loading rows</summary>
    public ISelectableItemsView View { get; }
    /// <summary>Layout used for loading rows</summary>
    public LoadingRowStyle Style { get; set; }
    /// <summary>Number of placeholder rows appended to loaded data</summary>
    public int LoadingCount => loadingCount;
    /// <summary>Number of loaded items excluding placeholders</summary>
    public int DataCount => data.Length;

    /// <summary>Creates a paged item list with stable identity matching</summary>
    /// <param name="style">Layout used for loading rows</param>
    /// <param name="key">Extracts a stable item identifier</param>
    /// <param name="equal">Optional comparison for items with matching identifiers</param>
    public PaginationItems(LoadingRowStyle style, Func<object, object> key, Func<object, object, bool>? equal = null)
    {
        Style = style; this.equal = equal ?? Equals; this.key = key;
        View = ItemsView.Create(items, item => item switch
        { SoundCloudTrack track => track.Title, LibraryItem entry => entry.Title, _ => "" },
            item => item is LoadingSlot ? item : this.key(item));
    }

    /// <summary>Replaces the backing collection for the page</summary>
    /// <param name="value">Items replacing the current page contents</param>
    public void SetData(IEnumerable<object> value) { data = value.ToArray(); Refresh(); }
    /// <summary>Updates the number of trailing placeholders</summary>
    /// <param name="count">Number of items</param>
    public void SetLoading(int count) { if (loadingCount == count) return; loadingCount = count; Refresh(); }
    private void Refresh()
    {
        var next = data.Concat(Enumerable.Range(0, loadingCount).Select(index => (object)new LoadingSlot(index))).ToArray();
        var prefix = 0;
        while (prefix < Math.Min(items.Count, next.Length) && equal(items[prefix], next[prefix])) prefix++;
        if (prefix == items.Count && prefix == next.Length) return;
        if (prefix == items.Count) { items.AddRange(next[prefix..]); return; }
        if (prefix == next.Length) { items.RemoveTail(prefix); return; }
        var wantedKeys = next.Select(key).ToHashSet();
        for (var i = prefix; i < next.Length; i++)
        {
            if (i >= items.Count) { items.AddRange(next[i..]); break; }
            if (equal(items[i], next[i])) continue;
            if (items[i] is LoadingSlot || Equals(key(items[i]), key(next[i])) || !wantedKeys.Contains(key(items[i])))
            { items[i] = next[i]; continue; }
            var match = -1;
            for (var j = i + 1; j < items.Count; j++)
                if (Equals(key(items[j]), key(next[i]))) { match = j; break; }
            if (match < 0) items.Insert(i, next[i]);
            else
            {
                items.Move(match, i);
                if (!equal(items[i], next[i])) items[i] = next[i];
            }
        }
        if (items.Count > next.Length) items.RemoveTail(next.Length);
    }

    // Report one range change for a page, rather than invalidating bindings and
    // rescanning the selected key for every individual appended track. Keep
    // incremental notifications so the presenter retains its scroll anchor.
    private sealed class PageCollection : ObservableCollection<object>
    {
        /// <summary>Appends a group of new page items</summary>
        /// <param name="added">Items to append in order</param>
        public void AddRange(object[] added)
        {
            CheckReentrancy();
            var start = Count;
            foreach (var item in added) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, start));
        }

        /// <summary>Removes items from the specified index to the end of the page</summary>
        /// <param name="start">Index of the first item to remove</param>
        public void RemoveTail(int start)
        {
            CheckReentrancy();
            var removed = this.Skip(start).ToArray();
            while (Count > start) Items.RemoveAt(Count - 1);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, start));
        }
    }
}

internal sealed class PaginationTemplate(IDataTemplate contentTemplate, Func<LibrarySkeleton> createSkeleton) : IDataTemplate
{
    /// <inheritdoc/>
    public FrameworkElement Build(TemplateContext context)
    {
        var content = contentTemplate.Build(context);
        var skeleton = createSkeleton(); skeleton.IsVisible = false;
        context.Register("page-item-content", content); context.Register("page-item-skeleton", skeleton);
        return new Grid().Columns("*").Rows("Auto").Children(content, skeleton);
    }
    /// <inheritdoc/>
    public void Bind(FrameworkElement view, object? item, int index, TemplateContext context)
    {
        var content = context.Get<FrameworkElement>("page-item-content");
        var skeleton = context.Get<LibrarySkeleton>("page-item-skeleton");
        var loading = item is LoadingSlot;
        content.IsVisible = !loading; skeleton.IsVisible = loading; skeleton.SetActive(loading);
        if (!loading) contentTemplate.Bind(content, item, index, context);
    }
    /// <inheritdoc/>
    public void Unbind(FrameworkElement view, object? item, int index, TemplateContext context)
    {
        context.Get<LibrarySkeleton>("page-item-skeleton").SetActive(false);
        if (item is not LoadingSlot) contentTemplate.Unbind(context.Get<FrameworkElement>("page-item-content"), item, index, context);
    }
}
