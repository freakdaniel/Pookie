using System.Net;
using System.Net.Http.Headers;

namespace Pookie.Audio;

// FFmpeg reads synchronously on the decoder worker, never on the UI or audio callback.
// Keep a few HTTP ranges in memory; the track cache downloads the full encoded file to disk.
internal sealed class HttpRangeStream(HttpClient http, Uri uri, long length, byte[] firstBlock, CancellationToken token,
    EncodedTrackCache? cache = null) : Stream
{
    private const int BlockSize = 256 * 1024;
    private readonly Dictionary<long, byte[]> blocks = new() { [0] = firstBlock };
    private long position;
    /// <summary>Last failure encountered while reading media, when available</summary>
    public Exception? ReadError { get; private set; }
    /// <inheritdoc/>
    public override bool CanRead => true;
    /// <inheritdoc/>
    public override bool CanSeek => true;
    /// <inheritdoc/>
    public override bool CanWrite => false;
    /// <inheritdoc/>
    public override long Length => length;
    /// <inheritdoc/>
    public override long Position { get => position; set => Seek(value, SeekOrigin.Begin); }

    // Decoder-worker only. A cached metadata block at EOF must not imply that
    // the intervening audio was downloaded: walk only adjacent cached blocks.
    /// <summary>Fraction of the encoded source available for contiguous playback</summary>
    public double BufferedFraction
    {
        get
        {
            if (cache != null) return cache.ContiguousEnd(uri, Volatile.Read(ref position), length, BlockSize) / (double)length;
            var start = Math.Max(0, position - 1) / BlockSize * BlockSize;
            if (!blocks.TryGetValue(start, out var block)) return 0;
            var end = start + block.Length;
            while (end < length && end % BlockSize == 0 && blocks.TryGetValue(end, out block))
                end += block.Length;
            return end / (double)length;
        }
    }

    /// <summary>Opens a range-backed stream, falling back to sequential reads when required</summary>
    /// <param name="http">Client used for network requests</param>
    /// <param name="uri">Resource address</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="cache">Optional cache for encoded audio</param>
    /// <returns>Stream that reads the resource through HTTP ranges</returns>
    public static Task<Stream> OpenAsync(HttpClient http, Uri uri, CancellationToken token, EncodedTrackCache? cache = null) =>
        AudioHttp.RetryAsync(stop => OpenCoreAsync(http, uri, cache, stop, token), token);

    private static async Task<Stream> OpenCoreAsync(HttpClient http, Uri uri, EncodedTrackCache? cache, CancellationToken attempt, CancellationToken token)
    {
        if (cache?.OpenSequential(uri, token) is { } sequential) return sequential;
        if (cache != null && await cache.ReadFirstAsync(uri, BlockSize, token) is { } saved)
        {
            cache.PrefetchRanges(uri, 0, saved.Total, BlockSize, token);
            return new HttpRangeStream(http, uri, saved.Total, saved.Data, token, cache);
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Range = new RangeHeaderValue(0, BlockSize - 1);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt);
        try
        {
            AudioStartup.Headers();
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.PartialContent)
                return cache != null ? cache.StartSequential(uri, response, token) : new ResponseStream(await response.Content.ReadAsStreamAsync(token), response, token);
            var range = response.Content.Headers.ContentRange;
            if (range?.From != 0 || range.To == null || range.Length == null || range.Length <= 0 || range.To >= BlockSize)
                throw new InvalidDataException("Invalid HTTP byte range.");
            var first = await ReadBoundedAsync(response.Content, BlockSize, attempt);
            if (first.Length != range.To + 1) throw new IOException("Incomplete HTTP byte range.");
            if (cache != null)
            {
                await cache.StoreFirstAsync(uri, range.Length.Value, first, token);
                cache.PrefetchRanges(uri, 0, range.Length.Value, BlockSize, token);
            }
            return new HttpRangeStream(http, uri, range.Length.Value, first, token, cache);
        }
        catch { response.Dispose(); throw; }
        finally { if (response.StatusCode == HttpStatusCode.PartialContent) response.Dispose(); }
    }

    internal static async Task<byte[]> ReadBoundedAsync(HttpContent content, int limit, CancellationToken token)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("Media response exceeds the buffer limit.");
        await using var stream = await content.ReadAsStreamAsync(token);
        using var memory = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (memory.Length == 0) AudioStartup.Body();
            if (memory.Length + read > limit) throw new InvalidDataException("Media response exceeds the buffer limit.");
            memory.Write(buffer, 0, read);
        }
        if (content.Headers.ContentLength is { } expected && memory.Length != expected) throw new IOException("Incomplete media response.");
        return memory.ToArray();
    }

    /// <inheritdoc/>
    /// <exception cref="IOException">The server returned an incomplete byte range</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested</exception>
    public override int Read(Span<byte> buffer)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var read = 0;
            while (read < buffer.Length && position < length)
            {
                var start = position / BlockSize * BlockSize;
                if (!blocks.TryGetValue(start, out var block))
                {
                    if (cache != null)
                        block = cache.ReadAsync(new(uri, BlockSize, start, Math.Min(BlockSize, length - start), length), token).GetAwaiter().GetResult();
                    else
                    {
                        block = AudioHttp.ReadAsync(http, uri, BlockSize, token, start, Math.Min(BlockSize, length - start), length).GetAwaiter().GetResult();
                    }
                    if (blocks.Count == 8) blocks.Remove(blocks.Keys.First());
                    blocks[start] = block;
                }
                var offset = (int)(position - start);
                var count = Math.Min(buffer.Length - read, block.Length - offset);
                if (count <= 0) throw new IOException("Incomplete HTTP byte range.");
                block.AsSpan(offset, count).CopyTo(buffer[read..]);
                read += count; position += count;
            }
            if (read > 0) cache?.PrefetchRanges(uri, position, length, BlockSize, token);
            return read;
        }
        catch (Exception error) { ReadError = error; throw; }
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <inheritdoc/>
    /// <exception cref="IOException">The requested position precedes the start of the stream</exception>
    /// <exception cref="ArgumentOutOfRangeException">The seek origin is invalid</exception>
    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = checked((origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => position, SeekOrigin.End => length, _ => throw new ArgumentOutOfRangeException(nameof(origin)) }) + offset);
        if (target < 0) throw new IOException("Cannot seek before the start.");
        return position = target;
    }
    /// <inheritdoc/>
    public override void Flush() { }
    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    internal sealed class ResponseStream(Stream stream, HttpResponseMessage response, CancellationToken token) : Stream
    {
        private long bytesRead;
        /// <summary>Fraction of the encoded source available for contiguous playback</summary>
        public double BufferedFraction => response.Content.Headers.ContentLength is > 0 and var total
            ? Math.Min(1, bytesRead / (double)total) : 0;
        /// <summary>Last failure encountered while reading media, when available</summary>
        public Exception? ReadError { get; private set; }
        /// <inheritdoc/>
        public override bool CanRead => true;
        /// <inheritdoc/>
        public override bool CanSeek => false;
        /// <inheritdoc/>
        public override bool CanWrite => false;
        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
        public override long Length => throw new NotSupportedException();
        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        /// <inheritdoc/>
        public override int Read(Span<byte> buffer)
        {
            try
            {
                var bytes = new byte[buffer.Length];
                var count = stream.ReadAsync(bytes, token).AsTask().GetAwaiter().GetResult();
                bytesRead += count;
                bytes.AsSpan(0, count).CopyTo(buffer);
                return count;
            }
            catch (Exception error) { ReadError = error; throw; }
        }
        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        /// <inheritdoc/>
        protected override void Dispose(bool disposing) { if (disposing) { stream.Dispose(); response.Dispose(); } base.Dispose(disposing); }
        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <inheritdoc/>
        public override void Flush() { }
        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">The stream does not support this operation</exception>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
