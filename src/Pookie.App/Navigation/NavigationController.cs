namespace Pookie.App;

/// <summary>Maintains bounded back/forward history and cancels superseded page loads.</summary>
internal sealed class NavigationController<TRoute, TSnapshot>(
    TRoute initial, Func<TRoute, TRoute, bool> matches, CancellationToken lifetime) : IDisposable
    where TSnapshot : class
{
    internal sealed class Entry(TRoute route)
    {
        internal TRoute Route { get; } = route;
        internal TSnapshot? Snapshot { get; set; }
        internal bool Pending { get; set; }
    }

    private const int Capacity = 100;
    private readonly List<Entry> history = [new(initial)];
    private CancellationTokenSource? loading;

    internal IReadOnlyList<Entry> History => history;
    internal int Index { get; private set; }
    internal long Generation { get; private set; }
    internal Entry Current => history[Index];
    internal bool CanGoBack => Index > 0;
    internal bool CanGoForward => Index + 1 < history.Count;
    internal bool HasLoad => loading != null;
    internal CancellationToken Token => loading?.Token ?? lifetime;

    internal CancellationToken RenewLoad()
    {
        CancelLoad();
        loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        return loading.Token;
    }

    internal void CancelLoad()
    {
        var previous = loading;
        loading = null;
        if (previous == null) return;
        try { previous.Cancel(); }
        finally { previous.Dispose(); }
    }

    internal long Begin(TRoute route, TSnapshot snapshot, bool pending)
    {
        Current.Snapshot = snapshot;
        if (!matches(Current.Route, route))
        {
            history.RemoveRange(Index + 1, history.Count - Index - 1);
            history.Add(new(route));
            if (history.Count > Capacity) history.RemoveAt(0);
            Index = history.Count - 1;
        }
        Current.Pending = pending;
        ++Generation;
        RenewLoad();
        return Generation;
    }

    internal void Complete(long generation)
    {
        if (generation == Generation) Current.Pending = false;
    }

    internal bool Move(int offset, Func<TSnapshot> capture)
    {
        var destination = Index + offset;
        if (destination < 0 || destination >= history.Count) return false;
        Current.Snapshot = capture();
        ++Generation;
        Index = destination;
        RenewLoad();
        return true;
    }

    internal void RemoveInactive(Predicate<TRoute> remove)
    {
        for (var i = history.Count - 1; i >= 0; --i)
        {
            if (i == Index || !remove(history[i].Route)) continue;
            history.RemoveAt(i);
            if (i < Index) --Index;
        }
    }

    internal void Reset()
    {
        ++Generation;
        CancelLoad();
        history.Clear();
        history.Add(new(initial));
        Index = 0;
    }

    /// <summary>Ends pending navigation when the window closes.</summary>
    public void Dispose() => CancelLoad();
}
