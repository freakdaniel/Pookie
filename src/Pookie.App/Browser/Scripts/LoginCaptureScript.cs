namespace Pookie.App.Browser;

internal static class LoginCaptureScript
{
    /// <summary>Builds the login observer with the site and API addresses for this host.</summary>
    public static string Read(string origin) => BrowserScript.WithOrigins("login-capture", origin);
}
