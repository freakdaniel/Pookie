using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Pookie.App.Storage;

namespace Pookie.Lyrics;

// Automatic resolution is independent of the audio player and UI dispatcher.
/// <summary>Coordinates provider searches, matching and persistent caching</summary>
public sealed partial class LyricsService : IDisposable
{
    private const int SpeedTimingVersion = 9;
    private static int SelectionVersion(LyricsIdentity identity, LyricsStatus status) =>
        status == LyricsStatus.Synced ? SpeedTimingVersion :
        status == LyricsStatus.NotFound && LyricsMatcher.ShortTitleKey(identity) != null ? 8 :
        LyricsMatcher.HasNightcoreOrCompoundTag(identity.Title) ? 7 :
        identity.Title.Contains(" +", StringComparison.Ordinal) ? 6 : 5;
    private readonly ILyricsProvider provider;
    private readonly Func<LyricsIdentity, string?, CancellationToken, Task<LyricsDocument?>>? lyricsFallback;
    private readonly string cache;
    private int initialPrunePending = 1;
    private readonly TimeProvider time;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentDictionary<string, (CancellationToken Token, Lazy<Task<LyricsResult>> Request)> pending = new();
    /// <summary>Opens the lyrics cache and configures the provider and optional clock</summary>
    /// <param name="provider">Source of lyrics and recording metadata</param>
    /// <param name="cacheDirectory">Directory for persisted lookup results</param>
    /// <param name="timeProvider">Optional clock for cache expiration</param>
    public LyricsService(ILyricsProvider provider, string cacheDirectory, TimeProvider? timeProvider = null)
        : this(provider, cacheDirectory, null, timeProvider) { }

    internal LyricsService(ILyricsProvider provider, string cacheDirectory,
        Func<LyricsIdentity, string?, CancellationToken, Task<LyricsDocument?>>? lyricsFallback, TimeProvider? timeProvider = null)
    {
        this.provider = provider; cache = cacheDirectory; time = timeProvider ?? TimeProvider.System;
        this.lyricsFallback = lyricsFallback;
        Directory.CreateDirectory(cache);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(cache, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Resolves lyrics for a recording, sharing matching in-flight requests and allowing a forced refresh</summary>
    /// <param name="identity">Metadata of the requested recording</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="force">Whether to bypass the cached result</param>
    /// <returns>Lookup outcome and any matching lyrics</returns>
    public async Task<LyricsResult> ResolveAsync(LyricsIdentity identity, CancellationToken token, bool force = false)
    {
        var key = identity.TrackId + ":" + identity.Fingerprint + ":" + identity.Isrc + (force ? ":force" : "");
        var entry = pending.AddOrUpdate(key,
            _ => NewRequest(), (_, previous) => previous.Token.IsCancellationRequested ? NewRequest() : previous);
        _ = entry.Request.Value.ContinueWith(_ =>
            ((ICollection<KeyValuePair<string, (CancellationToken, Lazy<Task<LyricsResult>>)>>)pending).Remove(new(key, entry)),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        try { return await entry.Request.Value.WaitAsync(token).ConfigureAwait(false); }
        finally
        {
            if (entry.Request.IsValueCreated && entry.Request.Value.IsCompleted)
                ((ICollection<KeyValuePair<string, (CancellationToken, Lazy<Task<LyricsResult>>)>>)pending).Remove(new(key, entry));
        }
        (CancellationToken, Lazy<Task<LyricsResult>>) NewRequest() => (token, new(() => ResolveCoreAsync(identity, force, token)));
    }

    private async Task<LyricsResult> ResolveCoreAsync(LyricsIdentity identity, bool force, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        token = linked.Token; token.ThrowIfCancellationRequested();
        // The player is constructed on the window thread. Scan the directory
        // on the first background lookup instead, then enforce the limit after writes.
        if (Interlocked.Exchange(ref initialPrunePending, 0) != 0) Prune();
        token.ThrowIfCancellationRequested();
        var path = CachePath(identity);
        var cached = await ReadAsync(path, LyricsJson.Default.LyricsCacheRecord, token).ConfigureAwait(false);
        if (cached is { Result.Document: { } cachedDocument })
        {
            var cleaned = LrcParser.CleanCachedWordTimestamps(cachedDocument);
            if (!ReferenceEquals(cachedDocument, cleaned))
                cached = cleaned.Status == LyricsStatus.Plain && cleaned.PlainText.Length == 0
                    ? null : cached with { Result = new(cleaned.Status, cleaned) };
        }
        if (!force && cached is { Complete: true } found && found.Fingerprint == identity.Fingerprint &&
            (found.Result.Status is LyricsStatus.Synced or LyricsStatus.Instrumental ||
                found.SelectionVersion == SelectionVersion(identity, found.Result.Status) && (identity.Isrc == null || identity.Isrc == found.Isrc)) &&
            time.GetUtcNow() - found.At < (found.Result.Status == LyricsStatus.NotFound ? TimeSpan.FromHours(24) : TimeSpan.FromDays(30)))
        {
            if (found.SelectionVersion < SpeedTimingVersion && found.Result is
                { Status: LyricsStatus.Synced, Document: { Source: LrclibClient.Name, ProviderId: not null } document } &&
                LyricsMatcher.HasUnaccountedTail(identity.Duration, document) &&
                LyricsMatcher.SpedUpOriginal(identity)?.Queries()[0] is { } query &&
                LyricsMatcher.Normalize(document.Title) == LyricsMatcher.Normalize(query.Title))
                return await RefreshSpeedTimingAsync(identity, query, found, path, token).ConfigureAwait(false);
            return Prepare(found.Result, identity);
        }

        var candidates = new List<LyricsCandidate>();
        var searched = new HashSet<(string Title, string Artist)>();
        var failed = false;
        try
        {
            var queries = identity.Queries();
            try
            {
                var exact = await RetryAsync(() => provider.GetAsync(queries[0], token), token).ConfigureAwait(false);
                if (exact != null) candidates.Add(exact);
            }
            catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
            var chosen = LyricsMatcher.Choose(identity, candidates);
            if (!LyricsMatcher.CanStopSearch(identity, chosen))
            {
                // Try original metadata first. Parenthesis-free titles are a bounded
                // fallback, also allowing a plain match to be upgraded to timed lyrics.
                var fallback = identity.Queries(stripParentheses: true).Except(queries)
                    .Where(query => !string.IsNullOrWhiteSpace(query.Title)).Take(2);
                foreach (var query in queries.Take(2).Concat(fallback))
                {
                    searched.Add((query.Title, query.Artist));
                    try { candidates.AddRange(await RetryAsync(() => provider.SearchAsync(query.Title, query.Artist, token), token).ConfigureAwait(false)); }
                    catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
                    chosen = LyricsMatcher.Choose(identity, candidates);
                    if (LyricsMatcher.CanStopSearch(identity, chosen)) break;
                }
            }
            var primary = queries[0];
            if ((chosen == null || chosen.ToDocument().Status == LyricsStatus.Plain) &&
                identity.Duration > 0 && double.IsFinite(identity.Duration) &&
                LyricsMatcher.GuestCredits(primary.Title) is { } credit &&
                searched.Add((credit.Title, primary.Artist)))
            {
                try
                {
                    var hits = await provider.SearchAsync(credit.Title, primary.Artist, token).ConfigureAwait(false);
                    var match = LyricsMatcher.ChooseGuestMatch(identity, primary, credit.Title, credit.Guests, hits);
                    if (chosen == null || match?.ToDocument().Status == LyricsStatus.Synced) chosen = match;
                }
                catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
            }
            token.ThrowIfCancellationRequested();
            LyricsResult result;
            if (chosen != null) { var document = chosen.ToDocument(); result = new(document.Status, document); }
            else result = failed ? new(LyricsStatus.Unavailable) : new(LyricsStatus.NotFound);
            var originalCandidates = candidates;
            if ((chosen == null || result.Status == LyricsStatus.Plain) && LyricsMatcher.SpedUpOriginal(identity) is { } original)
            {
                originalCandidates = new List<LyricsCandidate>(candidates);
                var originalQueries = original.Queries().Concat(original.Queries(stripParentheses: true)).Distinct()
                    .Where(query => !string.IsNullOrWhiteSpace(query.Title) && !searched.Contains((query.Title, query.Artist))).Take(4);
                var timed = AdaptOriginal();
                foreach (var query in timed ? [] : originalQueries)
                {
                    try { originalCandidates.AddRange(await RetryAsync(() => provider.SearchAsync(query.Title, query.Artist, token), token).ConfigureAwait(false)); }
                    catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
                    if (AdaptOriginal()) break;
                }
                bool AdaptOriginal()
                {
                    var adapted = LyricsMatcher.ChooseSpedUpOriginal(identity, originalCandidates);
                    if (adapted == null) return false;
                    var document = LyricsMatcher.SpedUpDocument(identity, adapted);
                    // Keep genuine version-specific text if the original only has
                    // Plain; usable adapted timestamps can upgrade a Plain result.
                    if (chosen == null || document.Status == LyricsStatus.Synced)
                    { chosen = adapted; result = new(document.Status, document); }
                    return document.Status == LyricsStatus.Synced;
                }
            }
            if (chosen == null || result.Status == LyricsStatus.Plain)
            {
                // Some uploads store artist/title in opposite fields. Only look
                // there after normal resolution; the matcher requires both fields
                // to match reciprocally before correcting their orientation.
                var reversed = identity.Queries().Concat(identity.Queries(stripParentheses: true)).Distinct()
                    .Select(query => (Title: query.Artist, Artist: query.Title))
                    .Where(query => !string.IsNullOrWhiteSpace(query.Title) && !string.IsNullOrWhiteSpace(query.Artist))
                    .Where(searched.Add).Take(4);
                foreach (var query in reversed)
                {
                    try { candidates.AddRange(await RetryAsync(() => provider.SearchAsync(query.Title, query.Artist, token), token).ConfigureAwait(false)); }
                    catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
                    if (LyricsMatcher.Choose(identity, candidates) is { } match)
                    {
                        chosen = match;
                        var document = match.ToDocument(); result = new(document.Status, document);
                        if (result.Status != LyricsStatus.Plain) break;
                    }
                }
            }
            if (chosen == null && !failed && identity.Duration > 0 && double.IsFinite(identity.Duration))
            {
                var query = queries[0];
                foreach (var fragment in LyricsMatcher.TitleFragments(query.Title))
                {
                    if (!searched.Add((fragment, query.Artist))) continue;
                    try
                    {
                        var hits = await provider.SearchAsync(fragment, query.Artist, token).ConfigureAwait(false);
                        chosen = LyricsMatcher.ChooseFragmentMatch(identity, query, hits);
                    }
                    catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; break; }
                    if (chosen == null) continue;
                    var document = chosen.ToDocument();
                    result = new(document.Status, document);
                    break;
                }
            }
            token.ThrowIfCancellationRequested();
            if (chosen == null) result = failed ? new(LyricsStatus.Unavailable) : new(LyricsStatus.NotFound);
            var resolved = chosen != null;
            var allowPlainFallback = result.Status is LyricsStatus.NotFound or LyricsStatus.Unavailable;
            if (lyricsFallback != null && (allowPlainFallback || result.Status == LyricsStatus.Plain && identity.TimingAvailable))
            {
                try
                {
                    var fallback = await lyricsFallback(identity, result.Document?.PlainText, token).ConfigureAwait(false);
                    if (fallback is { Status: LyricsStatus.Synced } ||
                        allowPlainFallback && fallback is { Status: LyricsStatus.Plain } && !string.IsNullOrWhiteSpace(fallback.PlainText))
                    {
                        result = new(fallback.Status, fallback);
                        resolved = true;
                    }
                }
                catch (Exception error) when (IsProviderFailure(error, token)) { failed = true; }
            }
            token.ThrowIfCancellationRequested();
            // Only infer a missing second title after both providers have exhausted full matches.
            if (!resolved && !failed && LyricsMatcher.ChooseCompoundTitle(identity, originalCandidates) is { } compound)
            {
                result = new(compound.Status, compound);
                resolved = true;
            }
            if (!resolved && failed) result = new(LyricsStatus.Unavailable);
            if (failed && cached is { Result.Document: not null } && cached.Fingerprint == identity.Fingerprint &&
                (!resolved || result.Status == LyricsStatus.Plain && cached.Result.Status == LyricsStatus.Synced))
            { result = cached.Result; resolved = false; }
            // Keep usable plain text offline, but retry an incomplete fallback lookup
            // instead of treating a transient failure as a finished selection.
            if (resolved || !failed && result.Status == LyricsStatus.NotFound)
            {
                try
                {
                    await WriteAsync(path, new LyricsCacheRecord(identity.Fingerprint, time.GetUtcNow(), result, !failed, SelectionVersion(identity, result.Status), identity.Isrc),
                        LyricsJson.Default.LyricsCacheRecord, token).ConfigureAwait(false);
                    Prune();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            return Prepare(result, identity);
        }
        catch (Exception error) when (IsProviderFailure(error, token))
        {
            return Prepare(cached is { Result.Document: not null } && cached.Fingerprint == identity.Fingerprint ? cached.Result : new(LyricsStatus.Unavailable), identity);
        }
    }

    private async Task<LyricsResult> RefreshSpeedTimingAsync(LyricsIdentity identity, LyricsQuery query,
        LyricsCacheRecord cached, string path, CancellationToken token)
    {
        var result = cached.Result;
        try
        {
            var hits = await provider.SearchAsync(query.Title, query.Artist, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var candidate = LyricsMatcher.ChooseSpedUpOriginal(identity, hits, result.Document);
            if (candidate != null && candidate.Id != result.Document!.ProviderId)
                result = new(LyricsStatus.Synced, LyricsMatcher.SpedUpDocument(identity, candidate));
            // Keep the original expiry. A failed request leaves the previous entry available offline.
            await WriteAsync(path, cached with { Result = result, SelectionVersion = SpeedTimingVersion },
                LyricsJson.Default.LyricsCacheRecord, token).ConfigureAwait(false);
        }
        catch (Exception error) when (IsProviderFailure(error, token) || error is UnauthorizedAccessException) { }
        return Prepare(result, identity);
    }

    private async Task<T> RetryAsync<T>(Func<Task<T>> request, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return await request().ConfigureAwait(false); }
            catch (Exception error) when (attempt < 3 && IsRetryable(error, token))
            {
                var wait = TimeSpan.FromMilliseconds(attempt switch { 0 => 750, 1 => 2000, _ => 4000 });
                if (error is LyricsRateLimitException rateLimit)
                {
                    // Preserve the server's cooldown, including across other requests.
                    if (rateLimit.RetryAfter > TimeSpan.FromSeconds(30)) throw;
                    if (rateLimit.RetryAfter > wait) wait = rateLimit.RetryAfter;
                }
                await Task.Delay(wait, time, token).ConfigureAwait(false);
            }
        }
    }
    private static bool IsProviderFailure(Exception error, CancellationToken token) => error is HttpRequestException or IOException or JsonException ||
        error is OperationCanceledException && !token.IsCancellationRequested;
    private static bool IsRetryable(Exception error, CancellationToken token) => error switch
    {
        HttpRequestException http => http.StatusCode == null || http.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)http.StatusCode >= 500,
        OperationCanceledException => !token.IsCancellationRequested,
        IOException => error is not InvalidDataException,
        JsonException => true,
        _ => false
    };
    private static LyricsResult Prepare(LyricsResult result, LyricsIdentity identity) =>
        !identity.TimingAvailable && result.Document is { Lines.Length: > 0 } document
            ? result with { Status = LyricsStatus.Plain, Document = document with { Lines = [] } } : result;
    private string CachePath(LyricsIdentity identity) => Path.Combine(cache, $"{identity.TrackId}-{identity.Fingerprint}.json");

    private static async Task<T?> ReadAsync<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken token)
    {
        using var lease = await CacheDirectoryGate.EnterAsync(Path.GetDirectoryName(path)!, token).ConfigureAwait(false);
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > LrclibClient.MaxResponseBytes * 2) return default;
            await using var input = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync(input, type, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return default; }
    }
    private static async Task WriteAsync<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken token)
    {
        using var lease = await CacheDirectoryGate.EnterAsync(Path.GetDirectoryName(path)!, token).ConfigureAwait(false);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
                await JsonSerializer.SerializeAsync(output, value, type, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    private void Prune()
    {
        using var lease = CacheDirectoryGate.Enter(cache);
        try
        {
            var files = new DirectoryInfo(cache).GetFiles("*.json").OrderBy(file => file.LastWriteTimeUtc).ToArray();
            var size = files.Sum(file => file.Length);
            foreach (var file in files)
            {
                if (size <= 50 * 1024 * 1024) break;
                size -= file.Length; file.Delete();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    /// <inheritdoc/>
    public void Dispose() { lifetime.Cancel(); lifetime.Dispose(); }
}
