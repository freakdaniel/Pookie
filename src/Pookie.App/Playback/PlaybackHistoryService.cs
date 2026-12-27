using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

/// <summary>Owns the audible interval and the one submission allowed for a playback selection</summary>
internal sealed class PlaybackHistoryService(SoundCloudWebClient api, TimeProvider clock)
{
    internal enum Outcome
    {
        /// <summary>Listen excluded from history</summary>
        Ignored,
        /// <summary>Listen submitted successfully</summary>
        Recorded,
        /// <summary>History submission failed</summary>
        Failed
    }

    private WebSession? session;
    private long timestamp;
    private double seconds, position;
    private bool audible;
    internal bool IsPending => session != null;
    internal string? Context { get; private set; }

    internal void Begin(bool enabled, string? context)
    {
        session = enabled ? api.Session : null;
        Context = context;
        seconds = position = 0;
        audible = false;
        timestamp = clock.GetTimestamp();
    }

    internal void Disable() => session = null;

    internal Task<Outcome>? Poll(long trackId, double current, bool playing, CancellationToken token)
    {
        if (session == null || api.Session != session || token.IsCancellationRequested) return null;
        var now = clock.GetTimestamp();
        var elapsed = clock.GetElapsedTime(timestamp, now).TotalSeconds;
        var delta = current - position;
        if (playing && audible && elapsed is > 0 and < 3 && delta > 0 && delta <= elapsed * 1.5 + .3)
            seconds += Math.Min(delta, elapsed);
        timestamp = now;
        position = current;
        audible = playing;
        if (seconds < 1) return null;

        var owner = session;
        session = null;
        return SubmitAsync(owner, trackId, Context, token);
    }

    private async Task<Outcome> SubmitAsync(WebSession owner, long trackId, string? context, CancellationToken token)
    {
        try
        {
            await api.RecordPlaybackAsync(trackId, context, token);
            if (token.IsCancellationRequested || api.Session != owner) return Outcome.Ignored;
            AppLog.For("Pookie.History").Debug("Событие прослушивания отправлено в SoundCloud");
            return Outcome.Recorded;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Outcome.Ignored; }
        catch (Exception error)
        {
            AppLog.For("Pookie.History").Warning("Не удалось записать прослушивание ({ErrorType}, HTTP {StatusCode})",
                error.GetType().Name, (error as SoundCloudException)?.StatusCode);
            return token.IsCancellationRequested || api.Session != owner ? Outcome.Ignored : Outcome.Failed;
        }
    }
}
