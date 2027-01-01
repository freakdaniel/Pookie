using Pookie.App.Storage;
using Pookie.Audio;
using Pookie.Logging;
using Pookie.SoundCloud;

namespace Pookie.App.Playback;

/// <summary>Owns audio preparation and cancels older selections independently of page navigation</summary>
internal sealed class PlaybackController(SoundCloudWebClient api, SoundCloudStreamResolver playbackResolver,
    HttpClient http, AppDataPaths dataPaths, CancellationToken lifetime) : IDisposable
{
    internal sealed record Prepared(SoundCloudTrack Track, AudioTransport Transport);

    private CancellationTokenSource? preparation;
    internal long Generation { get; private set; }
    internal readonly record struct State(bool Ready, bool Preparing, bool Paused);
    internal State Status { get; private set; }
    internal void Restore(State state) => Status = state;

    internal long Stop()
    {
        ++Generation;
        var previous = preparation;
        preparation = null;
        Status = default;
        if (previous != null)
        {
            try { previous.Cancel(); }
            finally { previous.Dispose(); }
        }
        return Generation;
    }

    internal long Begin()
    {
        Stop();
        preparation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        return Generation;
    }

    internal void Present(bool prepare) => Restore(new(Ready: false, Preparing: prepare, Paused: !prepare));
    internal void Fail() => Status = Status with { Ready = false };
    internal void FinishPreparation() => Status = Status with { Preparing = false };

    internal void SetPaused(IAudioPlayer? player, bool value)
    {
        Status = Status with { Paused = value };
        if (Status.Ready) player?.Pause(value);
    }

    internal void ConfirmReady(IAudioPlayer player)
    {
        Status = Status with { Ready = true };
        // Transport controls stay responsive while the source is being resolved.
        if (Status.Paused) player.Pause(true);
    }

    internal async Task<Prepared?> PrepareAsync(long generation, IAudioPlayer player, SoundCloudTrack track,
        Func<long, string>? demoSource, Func<bool> normalizeEnabled, Action preparingProtectedAudio)
    {
        if (generation != Generation || preparation == null) return null;
        var token = preparation.Token;
        bool Current() => generation == Generation && !token.IsCancellationRequested;
        // Keep the previous activity until the selected track is ready.
        var stopStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        await player.StopAsync();
        if (!Current()) return null;
        AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: асинхронная остановка аудио {DurationMs:F1} мс",
            track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(stopStarted).TotalMilliseconds);
        AudioSource source;
        if (demoSource != null) source = new(demoSource(track.Id), AudioTransport.File, track.DurationSeconds);
        else
        {
            var normalize = normalizeEnabled();
            (track, source) = await Task.Run(() => ResolveTrackAudioAsync(track, normalize, token), token);
            if (!normalizeEnabled() && source.NormalizationGainDb != 0)
                source = source with { NormalizationGainDb = 0 };
        }
        if (!Current()) return null;
        if (source.Transport == AudioTransport.WidevineHls)
            preparingProtectedAudio();
        AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: постоянная поправка по waveform {GainDb:F2} дБ", track.Id, source.NormalizationGainDb);
        var audioStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        await AudioStartup.MeasureAsync(track.Id, () => player.PlayAsync(source, token));
        if (!Current()) return null;
        AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: подготовка аудио {DurationMs:F1} мс",
            track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(audioStarted).TotalMilliseconds);
        return new(track, source.Transport);
    }

    internal static async Task<ResolvedPlayback> ResolveStreamAsync(ISoundCloudPlaybackResolver resolver, long id,
        CancellationToken token, TimeSpan? budget = null)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(budget ?? TimeSpan.FromSeconds(10));
        try
        {
            return await resolver.ResolveAsync(id, deadline.Token, ["progressive", "hls", "ctr-encrypted-hls"])
                .WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new SoundCloudException(Pookie.Localization.UiText.Get("soundcloud.service.unavailable"));
        }
        finally
        {
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: поиск потока {Elapsed:F1} мс, отмена {Cancelled}, таймаут {Timeout}",
                id, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                token.IsCancellationRequested, deadline.IsCancellationRequested && !token.IsCancellationRequested);
        }
    }

    private async Task<(SoundCloudTrack Track, AudioSource Source)> ResolveTrackAudioAsync(
        SoundCloudTrack track, bool normalize, CancellationToken token)
    {
        // These requests can complete synchronously from cache. Keep parsing
        // track metadata and waveform normalization away from input dispatch.
        var resolver = new WaveformGainResolver(http, dataPaths);
        var waveformUrl = track.WaveformUrl;
        var gainTask = normalize ? resolver.ResolveAsync(waveformUrl, token) : Task.FromResult(0d);
        var streamTask = ResolveStreamAsync(playbackResolver, track.Id, token);
        await Task.WhenAll(gainTask, streamTask);
        var resolved = await streamTask;
        if (resolved.UsedRegionalSource)
            AppLog.For("Pookie.Playback").Information("Трек {TrackId}: полный поток получен через региональный источник", track.Id);
        track = resolved.Track;
        var stream = resolved.Stream;
        var transport = stream.Protected ? AudioTransport.WidevineHls :
            stream.Protocol == "hls" ? AudioTransport.Hls : AudioTransport.Progressive;
        var gain = !normalize ? 0 : track.WaveformUrl == waveformUrl ? await gainTask : await resolver.ResolveAsync(track.WaveformUrl, token);
        return (track, new AudioSource(stream.Uri.AbsoluteUri, transport, stream.Duration)
            { LicenseAuthToken = stream.LicenseAuthToken, NormalizationGainDb = gain });
    }

    internal PlaybackQueueLoader CreateLoader(PlaybackQueue queue, Action changed,
        Func<PlaybackQueueSnapshot, CancellationToken, Task<RecommendationBatch>> recommend)
    {
        return new(queue, async (context, cursor, token) =>
        {
            if (context.Kind == PlaybackContextKind.Search)
            {
                var results = await api.GetSearchNextAsync(cursor, token);
                var ids = queue.Snapshot.Source.Select(entry => entry.Track.Id).ToHashSet();
                return new(results.Items.Select(item => item.Track).OfType<SoundCloudTrack>()
                    .Where(track => ids.Add(track.Id)).ToArray(), results.NextHref);
            }
            if (context.Kind == PlaybackContextKind.Feed)
            {
                var feed = await api.GetFeedActivitiesAsync(cursor, token);
                var ids = queue.Snapshot.Source.Select(entry => entry.Track.Id).ToHashSet();
                return new(feed.Entries.Where(entry => context.Key != "feed:originals" || !entry.IsRepost).Select(entry => entry.Item.Track)
                    .OfType<SoundCloudTrack>().Where(track => ids.Add(track.Id)).ToArray(), feed.NextHref);
            }
            if (context.LibraryCursor)
            {
                var page = await api.GetLibraryNextAsync(cursor, token);
                return new(page.Items.Where(item => item.Track != null).Select(item => item.Track!).ToArray(), page.NextHref);
            }
            return await api.GetNextPageAsync(cursor, token);
        }, changed, lifetime, recommend);
    }

    /// <summary>Cancels pending audio preparation and releases its linked token</summary>
    public void Dispose() => Stop();
}
