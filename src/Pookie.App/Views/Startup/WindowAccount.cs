using Aprillz.MewUI;
using Pookie.App.Auth;
using Pookie.App.Browser;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed class WindowAccount(bool allowPreview)
{
    internal PlayerWorkspace Workspace = null!;
    internal bool CanUseWorkspace => SignedIn.Value || allowPreview;
    internal SessionController Sessions { get; set; } = null!;
    internal SoundCloudUser? User;
    internal readonly ObservableValue<string> ProfileName = new(UiText.Get("account.status.signedOut"));
    internal readonly ObservableValue<bool> SignedIn = new(false);
    internal NativeBrowserSession? BrowserSession => Sessions.Browser;
}
