using Aprillz.MewUI;
using Pookie.App.Storage;
using Pookie.SoundCloud;
using System.Text.RegularExpressions;

namespace Pookie.App;

/// <summary>Shares artwork requests, decoded images and failed URL backoff across pages.</summary>
internal sealed partial class ArtworkLoader(HttpClient http, ImageDiskCache imageDiskCache,
    Func<double> dpiScale, Func<bool> isDisposed, CancellationToken lifetime)
{
    internal static readonly Storage.CacheBudget ArtworkCacheBudget = new(64L * 1024 * 1024);
    internal static long ArtworkBytes(ImageSource source) => (long)source.PixelWidth * source.PixelHeight * 4;
    internal readonly Storage.AsyncResourceCache<string, ImageSource> ArtworkRequests = new(256, ArtworkCacheBudget, ArtworkBytes);
    private readonly Storage.AsyncResourceCache<(string Url, int Side), ImageSource> TrackAvatarRequests = new(512, ArtworkCacheBudget, ArtworkBytes);
    internal readonly Storage.AsyncResourceCache<(string Url, int Side), ImageSource> CompactArtworkRequests = new(512, ArtworkCacheBudget, ArtworkBytes);

    internal readonly Storage.ResourceCache<long, ImageSource> CoverCache = new(256, ArtworkCacheBudget, ArtworkBytes);
    internal readonly Storage.ResourceCache<long, ImageSource> LibraryCoverCache = new(256, ArtworkCacheBudget, ArtworkBytes);
    private readonly SemaphoreSlim coverGate = new(4);
    internal readonly Storage.ResourceCache<string, ImageSource> CollectionImages = new(256, ArtworkCacheBudget, ArtworkBytes);
    private readonly Storage.ResourceCache<string, DateTimeOffset> unavailableArtwork = new(1024,
        new Storage.CacheBudget(512 * 1024), _ => 256);
    private static readonly TimeSpan ArtworkRetryDelay = TimeSpan.FromMinutes(2);

    internal bool CanShowSkeleton(string? url, bool failed)
    {
        if (!TryArtworkUri(url, out var uri)) return false;
        if (unavailableArtwork.ContainsKey(uri.AbsoluteUri)) return false;
        if (failed) unavailableArtwork[uri.AbsoluteUri] = DateTimeOffset.UtcNow + ArtworkRetryDelay;
        return !failed;
    }

    internal int CompactArtworkSide(double size) => Math.Clamp((int)Math.Ceiling(size * dpiScale()), 1, 256);

    internal Task<ImageSource?> CompactArtworkAsync(string? url, int side, ImageSource? cached = null)
    {
        if (cached != null && Math.Max(cached.PixelWidth, cached.PixelHeight) <= side)
            return Task.FromResult<ImageSource?>(cached);
        Task<ImageSource?> Load() => cached == null ? FetchCompactArtworkAsync(url!, side) :
            Task.Run<ImageSource?>(() => Storage.ArtworkImage.Resize(cached, side), lifetime);
        if (string.IsNullOrEmpty(url)) return cached == null ? Task.FromResult<ImageSource?>(null) : Load();
        return CompactArtworkRequests.GetAsync((url, side), Load, lifetime);
    }

    private async Task<ImageSource?> FetchCompactArtworkAsync(string url, int side)
    {
        await coverGate.WaitAsync(lifetime);
        try
        {
            var variant = side <= 100 ? ToArtworkVariantUrl(url, "-large") : ToLargeArtworkUrl(url);
            // At normal DPI, reuse older on-disk full covers when a small
            // variant is missing from the cache, including offline.
            var cachedAlternative = side <= 100 ? (variant != null ? url : ToLargeArtworkUrl(url)?.AbsoluteUri) : null;
            if (await FetchImageAsync(variant?.AbsoluteUri ?? url, lifetime, side, cachedAlternative) is { } thumbnail)
                return thumbnail;
            return variant == null ? null : await FetchImageAsync(url, lifetime, side);
        }
        finally { coverGate.Release(); }
    }

    internal Task<ImageSource?> TrackAvatarAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.FromResult<ImageSource?>(null);
        // Comments and sidebar fans use at most 44 DIP. Keep these sources
        // independent of 500px cover artwork, including after a DPI change.
        var side = Math.Clamp((int)Math.Ceiling(44 * dpiScale() / 32) * 32, 64, 256);
        return TrackAvatarRequests.GetAsync((url, side), () => FetchTrackAvatarAsync(url, side), lifetime);
    }

    internal async Task<ImageSource?> FetchTrackAvatarAsync(string url, int side)
    {
        await coverGate.WaitAsync(lifetime);
        try
        {
            // The API's "large" avatar is 100px. Preserve sharpness on very
            // high-DPI displays while still bounding the decoded source.
            if (side > 100 && ToLargeArtworkUrl(url) is { } larger &&
                await FetchImageAsync(larger.AbsoluteUri, lifetime, side) is { } image) return image;
            return await FetchImageAsync(url, lifetime, side);
        }
        finally { coverGate.Release(); }
    }

    internal Task<ImageSource?> SharedArtworkAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.FromResult<ImageSource?>(null);
        return ArtworkRequests.GetAsync(url, () => FetchSharedArtworkAsync(url), lifetime);
    }

    private async Task<ImageSource?> FetchSharedArtworkAsync(string url)
    {
        await coverGate.WaitAsync(lifetime);
        try { return await FetchLargeArtworkAsync(new SoundCloudTrack { ArtworkUrl = url }, lifetime); }
        finally { coverGate.Release(); }
    }

    internal static string? CollectionArtworkUrl(LibraryItem item) =>
        item.ArtworkUrl ?? item.Track?.ArtworkUrl ?? item.Track?.User?.AvatarUrl ?? item.User?.AvatarUrl;

    internal ImageSource? CachedCollectionArtwork(LibraryItem item)
    {
        if (item.Track is { } track && LibraryCoverCache.TryGetValue(track.Id, out var cover)) return cover;
        return CollectionArtworkUrl(item) is { } url ? CollectionImages.GetValueOrDefault(url) : null;
    }

    internal async Task<ImageSource?> GetCollectionArtworkAsync(LibraryItem item)
    {
        if (CachedCollectionArtwork(item) is { } existing) return existing;
        var url = CollectionArtworkUrl(item);
        // Tracks share the likes cache even when history contains no artwork URL.
        // Metadata-only collections still cache by their resolved image URL.
        var source = item.Track is { } track
            ? await GetLibraryArtworkAsync(track with { ArtworkUrl = url })
            : await SharedArtworkAsync(url);
        if (source != null && !isDisposed() && url != null)
        {
            CollectionImages[url] = source;
        }
        return source;
    }

    internal async Task<ImageSource?> GetLibraryArtworkAsync(SoundCloudTrack track)
    {
        if (!LibraryCoverCache.TryGetValue(track.Id, out var source))
        {
            source = await SharedArtworkAsync(track.ArtworkUrl ?? track.User?.AvatarUrl);
            if (source == null || isDisposed()) return null;
            LibraryCoverCache[track.Id] = source;
        }
        return source;
    }

    internal readonly Storage.AsyncResourceCache<string, ImageSource> TrackArtRequests = new(128, ArtworkCacheBudget, ArtworkBytes);

    internal Task<ImageSource?> GetTrackArtAsync(SoundCloudTrack track)
    {
        if (!Uri.TryCreate(track.TrackArtUrl, UriKind.Absolute, out var uri) || !SoundCloudWebClient.IsMediaUri(uri))
            return Task.FromResult<ImageSource?>(null);
        return TrackArtRequests.GetAsync(uri.AbsoluteUri, () => FetchTrackArtAsync(uri.AbsoluteUri), lifetime);
    }

    private async Task<ImageSource?> FetchTrackArtAsync(string url)
    {
        await coverGate.WaitAsync(lifetime);
        try { return await FetchImageAsync(url, lifetime); }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        { return null; }
        finally { coverGate.Release(); }
    }

    internal Task<ImageSource?> FetchImageAsync(string? url, CancellationToken token, int maximumSide = 1024,
        string? cachedAlternative = null)
    {
        if (token.IsCancellationRequested) return Task.FromCanceled<ImageSource?>(token);
        if (!TryArtworkUri(url, out var uri) ||
            unavailableArtwork.TryGetValue(uri.AbsoluteUri, out var retryAt) && retryAt > DateTimeOffset.UtcNow)
            return Task.FromResult<ImageSource?>(null);
        return Task.Run(async () =>
        {
            var image = await FetchImageCoreAsync(uri, maximumSide, cachedAlternative, token);
            if (image != null) unavailableArtwork.Remove(uri.AbsoluteUri);
            else unavailableArtwork[uri.AbsoluteUri] = DateTimeOffset.UtcNow + ArtworkRetryDelay;
            return image;
        }, token);
    }

    internal static bool TryArtworkUri(string? url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(url, UriKind.Absolute, out uri) && SoundCloudWebClient.IsMediaUri(uri);

    private async Task<ImageSource?> FetchImageCoreAsync(Uri uri, int maximumSide, string? cachedAlternative, CancellationToken token)
    {
        if (await ReadCachedArtworkAsync(uri.AbsoluteUri, maximumSide, token) is { } cached) return cached;
        if (cachedAlternative != null && await ReadCachedArtworkAsync(cachedAlternative, maximumSide, token) is { } alternative)
            return alternative;
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 4 * 1024 * 1024) return null;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            using var bytes = new MemoryStream();
            var buffer = new byte[8192]; int count;
            while ((count = await input.ReadAsync(buffer, token)) > 0)
            {
                if (bytes.Length + count > 4 * 1024 * 1024) return null;
                bytes.Write(buffer, 0, count);
            }
            var payload = bytes.ToArray();
            var image = PrepareImage(payload, maximumSide);
            await imageDiskCache.WriteAsync(uri.AbsoluteUri, payload, token);
            return image;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is HttpRequestException or ArgumentException) { return null; }
    }

    private async Task<ImageSource?> ReadCachedArtworkAsync(string url, int maximumSide, CancellationToken token)
    {
        var cached = await imageDiskCache.ReadAsync(url, token);
        if (cached == null) return null;
        try { return PrepareImage(cached, maximumSide); }
        catch (ArgumentException error)
        {
            Pookie.Logging.AppLog.Failure("Pookie.Artwork", "Повреждённая обложка в кеше; загружаем заново", error, Serilog.Events.LogEventLevel.Debug);
            return null;
        }
    }

    internal static ImageSource PrepareImage(byte[] payload, int maximumSide = 1024)
    {
        return Storage.ArtworkImage.Prepare(payload, maximumSide);
    }

    private async Task<ImageSource?> FetchLargeArtworkAsync(SoundCloudTrack track, CancellationToken token)
    {
        var largeUrl = ToLargeArtworkUrl(track.ArtworkUrl);
        if (largeUrl != null && !string.Equals(largeUrl.AbsoluteUri, track.ArtworkUrl, StringComparison.Ordinal))
        {
            var large = await FetchImageAsync(largeUrl.AbsoluteUri, token);
            if (large != null) return large;
        }
        return await FetchImageAsync(track.ArtworkUrl ?? track.User?.AvatarUrl, token);
    }

    internal static Uri? ToLargeArtworkUrl(string? artworkUrl) => ToArtworkVariantUrl(artworkUrl, "-t500x500");

    private static Uri? ToArtworkVariantUrl(string? artworkUrl, string suffix)
    {
        if (!Uri.TryCreate(artworkUrl, UriKind.Absolute, out var uri) || !SoundCloudWebClient.IsMediaUri(uri)) return null;
        var path = uri.AbsolutePath;
        var variant = ArtworkVariant().Match(path);
        if (!variant.Success || string.Equals(variant.Value, suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var variantPath = string.Concat(path.AsSpan(0, variant.Index), suffix, path.AsSpan(variant.Index + variant.Length));
        return new UriBuilder(uri) { Path = variantPath }.Uri;
    }

    [GeneratedRegex(@"-(?:large|t\d+x\d+)(?=\.[^./]+$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtworkVariant();
}
