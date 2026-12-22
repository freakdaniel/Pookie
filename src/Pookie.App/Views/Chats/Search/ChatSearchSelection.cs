using Pookie.App.Messages;

namespace Pookie.App;

/// <summary>Keeps the selected message stable while older history is indexed.</summary>
internal sealed class ChatSearchSelection
{
    internal ChatSearchHit[] Hits { get; private set; } = [];
    internal int Index { get; private set; } = -1;
    internal string Counter => Index >= 0 ? $"{Index + 1} / {Hits.Length}" :
        Hits.Length == 0 ? "" : Hits.Length.ToString(System.Globalization.CultureInfo.CurrentCulture);

    internal void Replace(ChatSearchHit[] hits, bool preserveSelection)
    {
        var current = preserveSelection && Index >= 0 ? Hits[Index] : null;
        Hits = hits;
        Index = current == null ? -1 : Array.FindIndex(hits,
            hit => hit.PeerId == current.PeerId && hit.Message.Id == current.Message.Id);
    }

    internal int Next(int direction)
    {
        if (Hits.Length == 0) return -1;
        if (Index < 0) return direction < 0 ? Hits.Length - 1 : 0;
        return (Index + direction + Hits.Length) % Hits.Length;
    }

    internal ChatSearchHit? Select(int index)
    {
        if (index < 0 || index >= Hits.Length) return null;
        Index = index;
        return Hits[index];
    }
}
