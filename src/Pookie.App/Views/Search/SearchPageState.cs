using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed class SearchPageState
{
    internal LibraryPage? Results;
    internal bool SearchLayoutPending;
    internal LibraryLoadingView SearchLoadingView { get; set; } = null!;
    internal readonly ObservableValue<SearchSection> Section = new(SearchSection.All);
    internal readonly ObservableValue<string> Query = new("");
}
