namespace Pookie.App.Browser;

internal static class LoginCaptureScript
{
    /// <summary>Builds the login observer with the site and API addresses for this host</summary>
    /// <param name="origin">Trusted page origin</param>
    /// <returns>Login capture script bound to the trusted origin</returns>
    public static string Read(string origin) => BrowserScript.WithOrigins("login-capture", origin);
}
