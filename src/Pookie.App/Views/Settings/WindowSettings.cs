using Aprillz.MewUI;
using Pookie.App.Storage;

namespace Pookie.App;

internal sealed class WindowSettings
{
    internal DispatcherTimer ConfigurationTimer { get; set; } = null!;
    internal AppConfiguration Preferences = new();
}
