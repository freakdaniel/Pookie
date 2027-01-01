using System.Diagnostics;
using Pookie.Logging;

namespace Pookie.Audio;

// The provider, cache and decoder run on different workers. Retain only the first
// timestamps for this play request, never addresses, request headers or audio data.
internal sealed class AudioStartup(long track)
{
    private static readonly AsyncLocal<AudioStartup?> active = new();
    private readonly long started = Stopwatch.GetTimestamp();
    private long headers, body, decoder, decoded, device;
    private int retries;
    private volatile bool finished;

    internal static async Task MeasureAsync(long track, Func<Task> play)
    {
        var previous = active.Value;
        var startup = new AudioStartup(track);
        active.Value = startup;
        var ready = false;
        try
        {
            await play().ConfigureAwait(false);
            ready = true;
        }
        finally
        {
            startup.finished = true;
            active.Value = previous;
            startup.Log(ready);
        }
    }

    private static AudioStartup? Current => active.Value is { finished: false } value ? value : null;
    private static void Mark(ref long stamp) => Interlocked.CompareExchange(ref stamp, Stopwatch.GetTimestamp(), 0);
    internal static void Headers() { if (Current is { } s) Mark(ref s.headers); }
    internal static void Body() { if (Current is { } s) Mark(ref s.body); }
    internal static void Decoder() { if (Current is { } s) Mark(ref s.decoder); }
    internal static void Decoded() { if (Current is { } s) Mark(ref s.decoded); }
    internal static void Device() { if (Current is { } s) Mark(ref s.device); }
    internal static void Retry(Exception error)
    {
        if (Current is not { } s) return;
        var retry = Interlocked.Increment(ref s.retries);
        if (retry <= 3 || retry % 10 == 0)
            AppLog.For("Pookie.Audio").Debug("Трек {TrackId}: retry={Retry} error={Error} http={Status} elapsed_ms={Elapsed:F0}",
                s.trackId, retry, error.GetType().Name, (int?)(error as HttpRequestException)?.StatusCode,
                Stopwatch.GetElapsedTime(s.started).TotalMilliseconds);
    }

    private readonly long trackId = track;
    private void Log(bool ready)
    {
        var end = Stopwatch.GetTimestamp();
        double? Ms(long from, long to) => from > 0 && to >= from ? Stopwatch.GetElapsedTime(from, to).TotalMilliseconds : null;
        AppLog.For("Pookie.Audio").Debug(
            "Трек {TrackId}: headers_at_ms={Headers:F1} first_body_at_ms={Body:F1} decoder_at_ms={Start:F1} decoder_ms={Decoder:F1} device_ms={Device:F1} retries={Retries} ready={Ready} total_ms={Total:F1}",
            trackId, Ms(started, headers), Ms(started, body), Ms(started, decoder), Ms(decoder, decoded), Ms(device, end), retries, ready, Ms(started, end));
    }
}
