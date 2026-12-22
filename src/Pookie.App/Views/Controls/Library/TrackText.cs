using System.Globalization;
using Pookie.Localization;

namespace Pookie.App;

/// <summary>Shared time and counter formatting for track lists, playback and sharing.</summary>
internal static class TrackText
{
    internal static string DetailAge(string? value)
    {
        if (!DateTimeOffset.TryParse(value, out var date)) return "";
        var elapsed = DateTimeOffset.UtcNow - date;
        if (elapsed.TotalMinutes < 1) return UiText.Get("time.justNowInline");
        if (elapsed.TotalHours < 1) return UiText.Format("time.ago.minutes", Math.Max(1, (int)elapsed.TotalMinutes));
        if (elapsed.TotalDays < 1) return UiText.Format("time.ago.hours", (int)elapsed.TotalHours);
        if (elapsed.TotalDays < 30) return UiText.Format("time.ago.days", (int)elapsed.TotalDays);
        if (elapsed.TotalDays < 365) return UiText.Format("time.ago.months", (int)(elapsed.TotalDays / 30));
        return UiText.Format("time.ago.years", (int)(elapsed.TotalDays / 365));
    }
    internal static string DetailCount(long? count) => count is { } value ? value.ToString("N0", CultureInfo.CurrentCulture) : "—";

    internal static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    internal static string ShortCount(long value) => value switch {
        >= 1000000 => (value / 1000000d).ToString("0.#", CultureInfo.CurrentCulture) + "M",
        >= 1000 => (value / 1000d).ToString("0.#", CultureInfo.CurrentCulture) + "K",
        _ => value.ToString(CultureInfo.InvariantCulture) };
}
