using System.Collections.ObjectModel;

namespace Pookie.App;

/// <summary>Updates inbox and message collections without resetting their scroll position or recycled rows.</summary>
internal static class ChatPageItems
{
    internal static void Apply<T>(ObservableCollection<T> current, IEnumerable<T> desired, Func<T, string> key)
    {
        // The source may itself be a projection of the collection being patched.
        var next = desired.ToArray();
        for (var i = 0; i < next.Length; i++)
        {
            var id = key(next[i]);
            var match = i;
            while (match < current.Count && key(current[match]) != id) match++;
            if (match == current.Count)
            {
                current.Insert(i, next[i]);
                continue;
            }

            if (match != i) current.Move(match, i);
            if (!EqualityComparer<T>.Default.Equals(current[i], next[i])) current[i] = next[i];
        }
        while (current.Count > next.Length) current.RemoveAt(current.Count - 1);
    }
}
