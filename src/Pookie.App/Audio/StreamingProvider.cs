using Pookie.Localization;
using System.Text;
using System.Security.Cryptography;
using System.Threading.Channels;
using SoundFlow.Codecs.FFMpeg;
using SoundFlow.Codecs.FFMpeg.Exceptions;
using SoundFlow.Enums;
using SoundFlow.Interfaces;
using SoundFlow.Metadata.Models;
using SoundFlow.Structs;

namespace Pookie.Audio;

internal sealed class AudioDecodeException(Exception cause)
    : InvalidOperationException(UiText.Get("audio.stream.decodeFailed"), cause);

// All HTTP and decoding runs on a worker. The audio callback only drains a bounded PCM queue.
internal sealed class StreamingProvider : ISoundDataProvider
{
    private readonly Channel<float[]> chunks = Channel.CreateBounded<float[]>(new BoundedChannelOptions(32)
        { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource cancellation;
    private readonly TaskCompletionSource<AudioFormat> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private float[]? chunk;
    private int chunkOffset;
    private long samplesPlayed;
    private long samplesPrepared;
    private long startingSample;
    private double downloadedEnd;
    private Func<double>? cachedEnd;
    private volatile bool buffering = true;
    private volatile bool ended;
    private Exception? error;
    private readonly double gainDb;
    private FixedTrackGain? trackGain;
    /// <summary>Fixed correction applied to decoded audio in decibels</summary>
    public double NormalizationGainDb => gainDb;
    /// <summary>Decoded channel layout, sample rate and sample representation</summary>
    public AudioFormat Format { get; private set; }
    /// <summary>Completes when the decoder reports its output format</summary>
    public Task<AudioFormat> Ready => ready.Task;
    /// <summary>Tracks the lifetime of the background decoding worker</summary>
    public Task Completion { get; }
    /// <summary>Known track length in seconds</summary>
    public double Duration { get; private set; }
    /// <summary>Current playback position in seconds, including the initial seek offset</summary>
    public double Seconds => Format.SampleRate == 0 ? 0 : (Interlocked.Read(ref samplesPlayed) + startingSample) / (double)(Format.SampleRate * Format.Channels);
    /// <summary>Furthest contiguous position prepared for playback, in seconds</summary>
    public double BufferedEnd => Format.SampleRate == 0 ? 0 : Math.Min(Duration > 0 ? Duration : double.MaxValue,
        Math.Max(Math.Max(Volatile.Read(ref downloadedEnd), cachedEnd?.Invoke() ?? 0), (Interlocked.Read(ref samplesPrepared) + startingSample) / (double)(Format.SampleRate * Format.Channels)));
    /// <summary>Indicates a temporary shortage of decoded samples</summary>
    public bool Buffering => buffering;
    /// <summary>Indicates that playback has consumed the end of the source</summary>
    public bool Ended => ended;
    /// <summary>Terminal decoder error, or null during normal playback</summary>
    public Exception? Error => error;
    /// <summary>Playback position in interleaved samples, saturated at the largest signed integer</summary>
    public int Position => (int)Math.Min(int.MaxValue, Interlocked.Read(ref samplesPlayed) + startingSample);
    /// <summary>Always -1 so a temporary underrun cannot be mistaken for a finite stream ending</summary>
    public int Length => -1;
    /// <summary>Always false because repositioning requires a new decoder</summary>
    public bool CanSeek => false;
    /// <summary>Floating-point PCM sample representation supplied to SoundFlow</summary>
    public SampleFormat SampleFormat => SampleFormat.F32;
    /// <summary>Decoded samples per second per channel</summary>
    public int SampleRate => Format.SampleRate;
    /// <summary>Whether the provider has released its resources</summary>
    public bool IsDisposed { get; private set; }
    /// <summary>No additional container metadata is exposed to SoundFlow</summary>
    public SoundFormatInfo? FormatInfo => null;
    /// <summary>Raised when the decoder reaches the end of the stream</summary>
    public event EventHandler<EventArgs>? EndOfStreamReached;
    /// <summary>Raised when the decoded playback position changes</summary>
    public event EventHandler<PositionChangedEventArgs>? PositionChanged;

    /// <summary>Prepares a decoder for a streaming source at the requested offset</summary>
    /// <param name="http">Client used for network requests</param>
    /// <param name="source">Audio source and playback metadata</param>
    /// <param name="offset">Starting playback position in seconds</param>
    /// <param name="allowed">Tests whether a requested media address is permitted</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="cache">Optional cache for encoded audio</param>
    /// <exception cref="ArgumentOutOfRangeException">The normalization gain is nonfinite or outside -24 to +6 dB</exception>
    public StreamingProvider(HttpClient http, AudioSource source, double offset, Func<Uri, bool> allowed, CancellationToken token,
        EncodedTrackCache? cache = null)
    {
        gainDb = source.NormalizationGainDb;
        if (!double.IsFinite(gainDb) || gainDb is < -24 or > 6) throw new ArgumentOutOfRangeException(nameof(source));
        cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Duration = source.Duration;
        Completion = Task.Run(async () =>
        {
            var stop = cancellation.Token;
            try
            {
                if (source.Transport == AudioTransport.WidevineHls)
                {
                    var uri = MediaUri(source.Location, allowed);
                    var manifest = await FetchAsync(http, uri, 1024 * 1024, stop);
                    var playlist = ProtectedHlsPlaylist.Parse(Encoding.UTF8.GetString(manifest), uri, allowed);
                    var init = CencAudioInitialization.Parse(await FetchAsync(http, playlist.Initialization, 1024 * 1024, stop));
                    using var session = await WidevineSession.OpenAsync(http, source.LicenseAuthToken ?? "", playlist.InitData, stop);
                    Duration = playlist.Duration;
                    var cacheSegments = playlist.Segments.Select(segment =>
                        (segment.Start, segment.Duration, Request: new EncodedTrackCache.Request(segment.Uri, 16 * 1024 * 1024))).ToArray();
                    if (cache != null) cachedEnd = () => CachedSegmentEnd(cache, cacheSegments, Seconds);
                    PrefetchSegments(cache, cacheSegments, offset, stop);
                    foreach (var segment in playlist.Segments.Where(segment => segment.Start + segment.Duration > offset))
                    {
                        stop.ThrowIfCancellationRequested();
                        await session.RenewAsync(stop);
                        var encrypted = cache == null ? await FetchAsync(http, segment.Uri, 16 * 1024 * 1024, stop)
                            : await cache.ReadAsync(new(segment.Uri, 16 * 1024 * 1024), stop);
                        var audio = CencAudioFragment.DecryptAdts(encrypted, init, session, stop);
                        Volatile.Write(ref downloadedEnd, segment.Start + segment.Duration);
                        try
                        {
                            await DecodeSegmentAsync(audio, Math.Max(0, offset - segment.Start), offset, stop, knownAdts: true);
                        }
                        finally { CryptographicOperations.ZeroMemory(audio); }
                    }
                }
                else if (source.Transport == AudioTransport.Hls)
                {
                    var uri = MediaUri(source.Location, allowed);
                    var bytes = cache == null ? await AudioHttp.ReadAsync(http, uri, 1024 * 1024, stop)
                        : await cache.ReadAsync(new(uri, 1024 * 1024), stop);
                    var playlist = HlsPlaylist.Parse(Encoding.UTF8.GetString(bytes), uri, allowed);
                    Duration = playlist.Duration;
                    HlsInitialization? loadedInitialization = null;
                    byte[]? initializationBytes = null;
                    var cacheSegments = playlist.Segments.Select(segment =>
                        (segment.Start, segment.Duration, Request: new EncodedTrackCache.Request(segment.Uri, 16 * 1024 * 1024, segment.Offset, segment.Length))).ToArray();
                    if (cache != null) cachedEnd = () => CachedSegmentEnd(cache, cacheSegments, Seconds);
                    cache?.Prefetch(playlist.Segments.OrderBy(segment => segment.Start + segment.Duration <= offset).SelectMany(segment =>
                        segment.Initialization is { } map ? new[] {
                            new EncodedTrackCache.Request(map.Uri, 1024 * 1024, map.Offset, map.Length),
                            new EncodedTrackCache.Request(segment.Uri, 16 * 1024 * 1024, segment.Offset, segment.Length) }
                            : [new EncodedTrackCache.Request(segment.Uri, 16 * 1024 * 1024, segment.Offset, segment.Length)]).Distinct().ToArray(), stop);
                    foreach (var segment in playlist.Segments.Where(segment => segment.Start + segment.Duration > offset))
                    {
                        stop.ThrowIfCancellationRequested();
                        byte[] data;
                        if (cache != null)
                            data = await cache.ReadAsync(new(segment.Uri, 16 * 1024 * 1024, segment.Offset, segment.Length), stop);
                        else data = await AudioHttp.ReadAsync(http, segment.Uri, 16 * 1024 * 1024, stop, segment.Offset, segment.Length);
                        Volatile.Write(ref downloadedEnd, segment.Start + segment.Duration);
                        if (segment.Initialization is { } map)
                        {
                            if (loadedInitialization != map)
                            {
                                var request = new EncodedTrackCache.Request(map.Uri, 1024 * 1024, map.Offset, map.Length);
                                initializationBytes = cache == null ? await FetchInitializationAsync(http, request, stop) : await cache.ReadAsync(request, stop);
                                if (initializationBytes.Length == 0) throw new IOException("Empty HLS initialization block.");
                                loadedInitialization = map;
                            }
                            var combined = new byte[checked(initializationBytes!.Length + data.Length)];
                            initializationBytes.CopyTo(combined, 0); data.CopyTo(combined, initializationBytes.Length);
                            data = combined;
                        }
                        await DecodeSegmentAsync(data, Math.Max(0, offset - segment.Start), offset, stop);
                    }
                }
                else
                {
                    using var stream = source.Transport == AudioTransport.File ? File.OpenRead(source.Location)
                        : await HttpRangeStream.OpenAsync(http, MediaUri(source.Location, allowed), stop, cache);
                    if (cache != null && stream is HttpRangeStream range)
                        cachedEnd = () => range.BufferedFraction * Duration;
                    if (stream is ProgressiveTrackDownload.Reader sequential)
                        cachedEnd = () => sequential.BufferedFraction * Duration;
                    await DecodeAsync(stream, offset, offset, stop);
                }
                if (!ready.Task.IsCompleted) throw new InvalidOperationException(UiText.Get("audio.stream.empty"));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { ready.TrySetCanceled(stop); }
            catch (Exception failure)
            {
                error = failure is DrmPlaybackException or AudioDecodeException ? failure : new InvalidOperationException(UiText.Get("audio.stream.decodeFailed"), failure);
                ready.TrySetException(error);
            }
            finally { chunks.Writer.TryComplete(); }
        });
    }

    private static void PrefetchSegments(EncodedTrackCache? cache,
        (double Start, double Duration, EncodedTrackCache.Request Request)[] segments, double position, CancellationToken token) =>
        cache?.Prefetch(segments.OrderBy(segment => segment.Start + segment.Duration <= position)
            .Select(segment => segment.Request).ToArray(), token);

    private static async Task<byte[]> FetchInitializationAsync(HttpClient http, EncodedTrackCache.Request request, CancellationToken token)
    {
        var data = await AudioHttp.ReadAsync(http, request.Uri, request.Maximum, token, request.Offset, request.Length);
        if (data.Length == 0) throw new InvalidDataException("Empty HLS initialization block.");
        return data;
    }

    private static double CachedSegmentEnd(EncodedTrackCache cache,
        (double Start, double Duration, EncodedTrackCache.Request Request)[] segments, double position)
    {
        var end = 0d;
        foreach (var segment in segments.Where(segment => segment.Start + segment.Duration > position))
        {
            if (!cache.Contains(segment.Request)) break;
            end = segment.Start + segment.Duration;
        }
        return end;
    }

    private static Task<byte[]> FetchAsync(HttpClient http, Uri uri, int maximum, CancellationToken token) =>
        AudioHttp.ReadAsync(http, uri, maximum, token);

    private async Task DecodeSegmentAsync(byte[] data, double skipSeconds, double offset, CancellationToken token, bool knownAdts = false)
    {
        var adts = AdtsSegment.Inspect(data);
        // SoundFlow 1.4.0 still probes the input with an explicit "aac" hint. Give it at least
        // three frames, but only pass the original samples to the playback queue.
        byte[]? probe = null;
        if (adts.ShortFrameCount > 0)
            probe = adts.ShortFrameCount == 1 ? [.. data, .. data, .. data] : [.. data, .. data];
        try
        {
            using var stream = new MemoryStream(probe ?? data, writable: false);
            await DecodeAsync(stream, skipSeconds, offset, token, knownAdts || adts.SampleRate != 0, adts);
        }
        finally
        {
            if (probe != null) CryptographicOperations.ZeroMemory(probe);
        }
    }

    private static ISoundDecoder OpenDecoder(Stream stream, bool aac, out AudioFormat detected)
    {
        var factory = new FFmpegCodecFactory();
        try
        {
            if (!aac)
                return factory.TryCreateDecoder(stream, out detected, AudioFormat.DvdHq)
                    ?? throw new InvalidOperationException("Unsupported audio format.");

            var decoder = factory.CreateDecoder(stream, "aac", AudioFormat.DvdHq)
                ?? throw new InvalidOperationException("Unsupported AAC format.");
            detected = new AudioFormat { Channels = decoder.Channels, SampleRate = decoder.SampleRate, Format = decoder.SampleFormat };
            return decoder;
        }
        catch (Exception error) when (error is FFmpegException or InvalidOperationException)
        {
            throw new AudioDecodeException(error);
        }
    }

    private async Task DecodeAsync(Stream stream, double skipSeconds, double offset, CancellationToken token,
        bool aac = false, AdtsSegment adts = default)
    {
        // FFmpeg 1.4.0 reports the source sample format, although Decode returns the requested F32.
        // It preserves source channels/rate, so configure the output device from these actual values.
        if (Format.SampleRate == 0) AudioStartup.Decoder();
        using var decoder = OpenDecoder(stream, aac, out var detected);
        var format = detected with { Format = SampleFormat.F32 };
        if (format.Channels is < 1 or > 8 || format.SampleRate <= 0)
            throw new AudioDecodeException(new InvalidDataException($"Unsupported decoded audio format: {format.Format}, {format.Channels} channels, {format.SampleRate} Hz."));
        if (Format.SampleRate == 0)
        {
            Format = format;
            startingSample = (long)(offset * format.SampleRate) * format.Channels;
            if (Duration <= 0 && decoder.Length > 0) Duration = decoder.Length / (double)(format.SampleRate * format.Channels);
            if (gainDb != 0) trackGain = new(format.SampleRate, format.Channels, gainDb);
            AudioStartup.Decoded();
            ready.TrySetResult(format);
        }
        else if (Format.Channels != format.Channels || Format.SampleRate != format.SampleRate)
            throw new InvalidOperationException("HLS audio format changed between segments.");

        var skip = (long)(skipSeconds * format.SampleRate) * format.Channels;
        // The bundled FFmpeg Seek reports success at a packet boundary, without
        // trimming to the requested sample or accounting for a segment's start PTS.
        // Keep the PCM and the reported clock aligned by discarding decoded frames.
        // For HLS this only decodes the selected segment's prefix.
        var buffer = new float[8192];
        var remaining = adts.SampleLimit(format.SampleRate, format.Channels);
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            var count = decoder.Decode(buffer.AsSpan(0, Math.Min(buffer.Length, remaining)));
            // FFmpeg's managed read callback turns an I/O failure into EOF; retain the real failure here.
            if (stream is HttpRangeStream { ReadError: { } rangeError }) throw rangeError;
            if (stream is HttpRangeStream.ResponseStream { ReadError: { } responseError }) throw responseError;
            if (stream is ProgressiveTrackDownload.Reader { ReadError: { } sequentialError }) throw sequentialError;
            if (count <= 0)
            {
                if (adts.ShortFrameCount > 0) throw new InvalidOperationException("Incomplete AAC segment.");
                break;
            }
            if (adts.ShortFrameCount > 0) remaining -= count;
            // The PCM queue is intentionally small. Progressive downloads retain
            // encoded HTTP blocks too; estimate their time boundary by file size.
            // This is approximate for variable-bitrate files, unlike HLS timestamps.
            var fraction = stream switch
            {
                HttpRangeStream range => range.BufferedFraction,
                HttpRangeStream.ResponseStream response => response.BufferedFraction,
                ProgressiveTrackDownload.Reader sequential => sequential.BufferedFraction,
                _ => 0
            };
            if (fraction > 0 && Duration > 0)
                Volatile.Write(ref downloadedEnd, fraction * Duration);
            var discard = (int)Math.Min(skip, count);
            skip -= discard;
            if (discard < count)
            {
                var pcm = buffer[discard..count];
                trackGain?.Apply(pcm);
                await chunks.Writer.WriteAsync(pcm, token);
            }
            Interlocked.Add(ref samplesPrepared, count - discard);
        }
    }

    private static Uri MediaUri(string value, Func<Uri, bool> allowed) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && allowed(uri)
        ? uri : throw new InvalidOperationException(UiText.Get("audio.stream.invalidUrl"));

    // Async consumers can wait for decoded data. The real-time callback keeps
    // using ReadBytes without ever waiting for the decoder or the network.
    internal ValueTask<bool> WaitForDataAsync(CancellationToken token) =>
        chunk != null ? ValueTask.FromResult(true) : chunks.Reader.WaitToReadAsync(token);

    /// <summary>Drains decoded samples into the caller's buffer without waiting for network reads</summary>
    /// <param name="buffer">Destination for decoded audio samples</param>
    /// <returns>Buffer length including silence during buffering, or zero after disposal or end of stream</returns>
    public int ReadBytes(Span<float> buffer)
    {
        if (IsDisposed) return 0;
        var copied = 0;
        while (copied < buffer.Length)
        {
            if (chunk == null && !chunks.Reader.TryRead(out chunk)) break;
            var count = Math.Min(buffer.Length - copied, chunk!.Length - chunkOffset);
            chunk.AsSpan(chunkOffset, count).CopyTo(buffer[copied..]);
            copied += count; chunkOffset += count;
            if (chunkOffset == chunk.Length) { chunk = null; chunkOffset = 0; }
        }
        Interlocked.Add(ref samplesPlayed, copied);
        if (copied > 0) PositionChanged?.Invoke(this, new(Position));
        buffering = copied < buffer.Length && !chunks.Reader.Completion.IsCompleted;
        if (copied == 0 && chunks.Reader.Completion.IsCompleted)
        {
            if (!ended) { ended = true; EndOfStreamReached?.Invoke(this, EventArgs.Empty); }
            return 0;
        }
        buffer[copied..].Clear();
        return buffer.Length;
    }
    /// <summary>Direct seeking is unsupported. Restart decoding at the requested timestamp</summary>
    /// <param name="sampleOffset">Requested position in samples</param>
    /// <exception cref="NotSupportedException">The decoder must be restarted to change position</exception>
    public void Seek(int sampleOffset) => throw new NotSupportedException("Restart the provider at the requested time.");
    /// <inheritdoc/>
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        cancellation.Cancel();
        _ = Completion.ContinueWith(_ => cancellation.Dispose(), TaskScheduler.Default);
    }
}
