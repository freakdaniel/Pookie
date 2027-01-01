using System.Text.Json;

namespace Pookie.SoundCloud;

// A territory restriction can replace the catalogue tier with NOT_APPLICABLE.
// Remember only explicit Go+ observations, never a user's subscription or stream authorization.
internal sealed class GoPlusCatalog
{
    private const int Capacity = 8192;
    private const int RetrySeconds = 5 * 60;
    private const long LifetimeSeconds = 7 * 24 * 60 * 60;
    private const long RefreshSeconds = 3600;
    private const string FileName = "go-plus.json";
    private readonly Dictionary<long, long> confirmed = [];
    private readonly Dictionary<long, long> retryAfter = [];
    private readonly Dictionary<long, (long[] Batch, Task Check, CancellationToken Owner)> pending = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool loaded;
    internal Func<long[], CancellationToken, Task<long[]>>? Lookup { get; set; }

    internal Func<long[], CancellationToken, Task<(long[] Paid, long[] Free)>>? TierLookup { get; set; }

    private static bool IsFree(SoundCloudTrack track) =>
        track.MonetizationModel is "AD_SUPPORTED" or "BLACKBOX" or "SUB_MID_TIER" ||
        track.Policy is "ALLOW" or "MONETIZE" || track.Access == "playable";

    private static bool Unknown(SoundCloudTrack track) =>
        track is { Id: > 0, MonetizationModel: null or "" or "NOT_APPLICABLE" } && !IsFree(track);

    private bool Known(long id, long now) => confirmed.TryGetValue(id, out var seen) && now - seen is >= 0 and < LifetimeSeconds;

    internal async Task ApplyAsync(string? directory, SoundCloudTrack[] tracks, CancellationToken token, bool playback = false)
    {
        if (tracks.Length == 0) return;
        var file = directory == null ? null : Path.Combine(directory, FileName);
        var checks = new HashSet<Task>();
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!loaded && file != null)
            {
                await Task.Run(() => Restore(file, now), token).ConfigureAwait(false);
                loaded = true;
            }

            var changed = false;
            foreach (var track in tracks)
            {
                if (track is not { Id: > 0 }) continue;
                if (track.IsGoPlus)
                {
                    pending.Remove(track.Id);
                    if (confirmed.TryGetValue(track.Id, out var previous) && previous <= now && previous > now - RefreshSeconds) continue;
                    confirmed[track.Id] = now;
                    changed = true;
                }
                else if (IsFree(track))
                {
                    pending.Remove(track.Id);
                    changed |= confirmed.Remove(track.Id);
                }
            }
            if (changed) await PersistAsync(file).ConfigureAwait(false);
            var lookup = Lookup;
            var tiers = TierLookup;
            if (lookup != null || tiers != null)
            {
                var missing = new HashSet<long>();
                foreach (var track in tracks)
                {
                    if (!Unknown(track) || track.Sharing is not (null or "public") ||
                        !(track.Policy is "BLOCK" or "SNIP" || track.Access is "blocked" or "preview") ||
                        Known(track.Id, now) || retryAfter.GetValueOrDefault(track.Id) > now) continue;
                    if (pending.TryGetValue(track.Id, out var existing) && !existing.Owner.IsCancellationRequested) checks.Add(existing.Check);
                    else missing.Add(track.Id);
                }
                if (missing.Count > 0)
                {
                    var ids = missing.ToArray();
                    var check = Task.Run(() => CheckAsync(lookup, tiers, ids, file, playback, token));
                    foreach (var id in ids) pending[id] = (ids, check, token);
                    checks.Add(check);
                }
            }
            if (checks.Count == 0) { ApplyKnown(tracks, now); return; }
        }
        finally { gate.Release(); }

        // Wait only for this page's IDs. Unrelated pages never wait behind a network request.
        await Task.WhenAll(checks).WaitAsync(token).ConfigureAwait(false);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { ApplyKnown(tracks, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
        finally { gate.Release(); }
    }

    private void ApplyKnown(SoundCloudTrack[] tracks, long now)
    {
        for (var i = 0; i < tracks.Length; i++)
            if (Unknown(tracks[i]) && Known(tracks[i].Id, now))
                tracks[i] = tracks[i] with { MonetizationModel = "SUB_HIGH_TIER" };
    }

    private async Task CheckAsync(Func<long[], CancellationToken, Task<long[]>>? lookup,
        Func<long[], CancellationToken, Task<(long[] Paid, long[] Free)>>? tiers, long[] ids, string? file,
        bool playback, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(playback ? 2 : 6));
        HashSet<long>? free = null;
        HashSet<long>? matches;
        try
        {
            token.ThrowIfCancellationRequested();
            if (tiers != null)
            {
                var result = await tiers(ids, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                matches = result.Paid.ToHashSet();
                free = result.Free.ToHashSet();
            }
            else matches = (await lookup!(ids, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false)).ToHashSet();
        }
        catch (Exception e) when (e is HttpRequestException or SoundCloudException or IOException or JsonException
            or OperationCanceledException or TimeoutException or ObjectDisposedException)
        {
            // A transport failure says nothing about the tier. Let the next page retry.
            matches = null;
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var changed = false;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var id in ids)
            {
                // A cache clear or a newer primary response supersedes a pending check.
                if (pending.GetValueOrDefault(id).Batch != ids) continue;
                pending.Remove(id);
                if (matches == null || token.IsCancellationRequested) continue;
                if (matches.Contains(id))
                {
                    confirmed[id] = now;
                    changed = true;
                }
                else if (free == null || free.Contains(id)) retryAfter[id] = now + RetrySeconds;
            }
            if (retryAfter.Count > Capacity) retryAfter.Clear();
            if (changed) await PersistAsync(file).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private async Task PersistAsync(string? file)
    {
        if (confirmed.Count > Capacity)
            foreach (var id in confirmed.OrderBy(pair => pair.Value).Take(confirmed.Count - Capacity).Select(pair => pair.Key).ToArray())
                confirmed.Remove(id);
        if (file != null) await Task.Run(() => Save(file)).ConfigureAwait(false);
    }

    internal async Task ClearAsync(string? directory, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            pending.Clear();
            retryAfter.Clear();
            confirmed.Clear();
            if (directory != null)
                await Task.Run(() => File.Delete(Path.Combine(directory, FileName)), token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private void Restore(string file, long now)
    {
        try
        {
            if (new FileInfo(file) is not { Exists: true, Length: <= 300000 }) return;
            var saved = JsonSerializer.Deserialize(File.ReadAllBytes(file), SoundCloudJson.Default.DictionaryInt64Int64);
            if (saved == null || saved.Count > Capacity) return;
            foreach (var (id, seen) in saved)
                if (id > 0 && seen <= now && seen > now - LifetimeSeconds) confirmed[id] = seen;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void Save(string file)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (confirmed.Count == 0) { File.Delete(file); return; }
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(confirmed, SoundCloudJson.Default.DictionaryInt64Int64));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
