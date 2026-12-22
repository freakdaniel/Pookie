using System.Net;

namespace Pookie.App;

/// <summary>Formats public links, message text and the HTML copied from the widget tab.</summary>
internal static class ShareContent
{
    internal static Uri? TrackLink(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var url) &&
        url.Scheme is "https" or "http" && url.Host is "soundcloud.com" or "www.soundcloud.com" && url.UserInfo == ""
            ? new UriBuilder(url) { Scheme = "https", Port = -1 }.Uri : null;

    internal static string BuildShareEmbed(Uri url, bool visual, bool playlist, string color)
    {
        var hex = color.Trim();
        if (hex.Length != 7 || hex[0] != '#' || !hex.AsSpan(1).ToString().All(char.IsAsciiHexDigit)) return "";
        var canonical = new UriBuilder(url) { Fragment = "" }.Uri.AbsoluteUri;
        var source = "https://w.soundcloud.com/player/?url=" + Uri.EscapeDataString(canonical) +
            "&color=" + Uri.EscapeDataString(hex.ToLowerInvariant()) + "&auto_play=false&visual=" + (visual ? "true" : "false");
        var height = visual || playlist ? 450 : 166;
        return $"<iframe width=\"100%\" height=\"{height}\" scrolling=\"no\" frameborder=\"no\" allow=\"autoplay\" title=\"SoundCloud player\" src=\"{WebUtility.HtmlEncode(source)}\"></iframe>";
    }

    internal static string SharedMessageDraft(string existing, string comment, string link)
    {
        var addition = string.Join("\n", new[] { comment.Trim(), link }.Where(s => s.Length > 0));
        if (addition.Length == 0) return existing;
        return existing.TrimEnd() is { Length: > 0 } text ? text == addition ? existing : text + "\n" + addition : addition;
    }
}
