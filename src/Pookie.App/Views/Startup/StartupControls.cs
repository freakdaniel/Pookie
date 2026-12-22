using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class StartupControls
{
    internal Task StartupMinimumDisplay = Task.CompletedTask;
    internal Grid Splash { get; set; } = null!;
    internal StackPanel StartupBrand { get; set; } = null!;
    internal Grid StartupBrandLayer { get; set; } = null!;
    internal LoadingSpinner StartupSpinner { get; set; } = null!;
}
