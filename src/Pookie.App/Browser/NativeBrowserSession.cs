using Aprillz.MewUI;
using Pookie.App.Diagnostics;
using System.Text.Json;
using Pookie.SoundCloud;
using Pookie.Localization;

namespace Pookie.App.Browser;

// One live website per account.
internal sealed class NativeBrowserSession(WebSession account) : IDisposable, IAsyncDisposable, ISoundCloudBrowserTransport, IStudioUploadTransport, ISoundCloudSessionVerifier, ISoundCloudPlaybackContinuation, IBrowserAudioSession
{
    /// <inheritdoc/>
    public SoundCloudTransportCapabilities Capabilities => SoundCloudTransportCapabilities.All & ~SoundCloudTransportCapabilities.SystemPlaylistPrivacy;
    // A token rotation must preserve the identity used by in-flight UI operations.
    private WebSession account = account.SessionId == null ? account with { SessionId = Guid.NewGuid().ToString("N") } : account;
    private readonly BrowserRequestLog requestLog = new();
    private readonly SemaphoreSlim requests = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Lock sync = new();
    private readonly EmbeddedWebWorker? embedded;
    private Task embeddedClosing = Task.CompletedTask;
    internal EmbeddedWebWorker? Embedded => embedded;

    internal NativeBrowserSession(Window window, WebSession account, string? fixtureUri = null, string? profilePath = null)
        : this(account)
    {
        embedded = new EmbeddedWebWorker(window, Account, fixtureUri, profilePath);
        embedded.Changed += BrowserChanged;
    }

    /// <inheritdoc/>
    public event Action<BrowserRequestEvent>? Changed;
    /// <summary>Returns the current session snapshot under the session lock</summary>
    public WebSession Account { get { lock (sync) return account; } }

    /// <summary>Propagates an updated snapshot to the active worker</summary>
    /// <param name="updated">New account snapshot</param>
    /// <exception cref="ArgumentException">The supplied session is invalid</exception>
    /// <exception cref="OperationCanceledException">The browser session has shut down</exception>
    /// <exception cref="InvalidOperationException">The supplied session belongs to a different account</exception>
    public void UpdateAccount(WebSession updated)
    {
        if (!updated.IsValid()) throw new ArgumentException(UiText.Get("auth.session.invalid"));
        lock (sync)
        {
            lifetime.Token.ThrowIfCancellationRequested();
            if (account.ClientId != updated.ClientId || account.UserAgent != updated.UserAgent ||
                account.SessionId != null && account.SessionId != updated.SessionId ||
                account.VerifiedUserId != null && account.VerifiedUserId != updated.VerifiedUserId)
                throw new InvalidOperationException(UiText.Get("auth.session.updateMismatch"));
            account = updated;
            embedded?.UpdateAccount(updated);
        }
        Changed?.Invoke(new("session") { Session = updated });
    }

    private void BrowserChanged(BrowserRequestEvent message)
    {
        StartupLog.BrowserChallenge(message);
        requestLog.Observe(message, embedded!.DiagnosticInstance);
        if (message.Kind == "session" && message.Session?.IsValid() == true)
            lock (sync) account = message.Session;
        if (message.Kind == "protection-session" && message.DataDomeClientId is { } value)
            lock (sync) account.UpdateDataDomeClientId(value);
        Changed?.Invoke(message);
    }

    /// <summary>Requests the website profile and rejects an unexpected account change</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Profile of the authenticated account</returns>
    /// <exception cref="InvalidOperationException">The response contains no account profile</exception>
    /// <exception cref="SoundCloudException">The browser switched to a different account</exception>
    public async Task<SoundCloudUser> GetMeAsync(CancellationToken token = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "me"), token);
        if (result.User is not { Id: > 0 and <= 9007199254740991 } user) throw new InvalidOperationException(UiText.Get("soundcloud.profile.missing"));
        var current = Account;
        if (current.VerifiedUserId is { } expected && expected != user.Id)
            throw new SoundCloudException(UiText.Get("auth.browser.accountChanged"), 401) { SessionRejected = true };
        return user;
    }

    private void ApplyVerifiedProfile(BrowserRequestCommand command, BrowserRequestEvent result)
    {
        if (result.Session == null && (command.Operation != "me" || result.User == null)) return;
        var current = Account;
        if (result.Session is { } updated)
        {
            if (current.VerifiedUserId is not { } expected || result.User?.Id != expected || updated.VerifiedUserId != expected ||
                updated.ClientId != current.ClientId || updated.UserAgent != current.UserAgent || updated.SessionId != current.SessionId)
                throw new SoundCloudException(UiText.Get("auth.session.refreshUnconfirmed"), 401);
            UpdateAccount(current with { AccessToken = updated.AccessToken });
        }
        else if (current.VerifiedUserId == null && result.User is { Id: > 0 and <= 9007199254740991 } user)
            UpdateAccount(current with { VerifiedUserId = user.Id });
    }

    private static SoundCloudException RequestUnauthorized(BrowserRequestEvent result) => new(
        result.SessionRejected ? UiText.Get("auth.session.signInUnconfirmed") :
            UiText.Get("soundcloud.auth.requestUnauthorized"), 401) { SessionRejected = result.SessionRejected };

    internal async Task ResetBlockedBrowserAsync(CancellationToken token)
    {
        if (embedded is not { IsBlocked: true } web) return;
        await requests.WaitAsync(token).ConfigureAwait(false);
        try { if (web.IsBlocked) await web.ResetAsync().ConfigureAwait(false); }
        finally { requests.Release(); }
    }

    /// <inheritdoc/>
    public async Task PrepareSessionAsync(CancellationToken cancellationToken = default) =>
        _ = await GetMeAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The follow request requires a signature from the browser</exception>
    public async Task<string> GetFollowSignatureAsync(long userId, long artistId, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "follow-signature", UserId: userId, ArtistId: artistId), cancellationToken);
        using var json = JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("soundcloud.subscription.missingSignature")));
        return json.RootElement.GetProperty("signature").GetString() ?? throw new SoundCloudException(UiText.Get("soundcloud.subscription.missingSignature"));
    }

    /// <inheritdoc/>
    public async Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "like", userId, trackId, liked), token);

    /// <inheritdoc/>
    public async Task RecordPlaybackAsync(long trackId, string? contextUrn = null, CancellationToken cancellationToken = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "play-history", TrackId: trackId, ContextUrn: contextUrn), cancellationToken);

    /// <inheritdoc/>
    public async Task CompletePlaybackAsync(long trackId, string? contextUrn, CancellationToken cancellationToken) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "play-event", TrackId: trackId, ContextUrn: contextUrn), cancellationToken);

    /// <inheritdoc/>
    public async Task SetRepostedAsync(long trackId, bool reposted, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "repost", TrackId: trackId, Reposted: reposted), token);

    /// <inheritdoc/>
    public async Task SetPlaylistLikedAsync(long userId, long playlistId, bool liked, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "playlist-like", UserId: userId, PlaylistId: playlistId, Liked: liked), token);

    /// <inheritdoc/>
    public async Task SetPlaylistRepostedAsync(long playlistId, bool reposted, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "playlist-repost", PlaylistId: playlistId, Reposted: reposted), token);

    /// <inheritdoc/>
    public async Task SetFollowingAsync(long userId, long artistId, bool following, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "follow", UserId: userId, ArtistId: artistId, Following: following), token);

    /// <inheritdoc/>
    public async Task AddToPlaylistAsync(long userId, long playlistId, long trackId, CancellationToken token = default) =>
        _ = await RequestAsync(new(Guid.NewGuid().ToString("N"), "playlist-add", UserId: userId, PlaylistId: playlistId, TrackId: trackId), token);
    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The response contains no created playlist</exception>
    public async Task<JsonDocument> CreatePlaylistAsync(PlaylistCreateRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "playlist-create", Playlist: request), cancellationToken);
        return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("soundcloud.playlist.missingCreatedPlaylist")));
    }

    /// <inheritdoc/>
    public async Task<JsonDocument> EditPlaylistAsync(PlaylistEditRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new BrowserRequestCommand(Guid.NewGuid().ToString("N"), "playlist-edit") { Edit = request }, cancellationToken);
        return JsonDocument.Parse(result.Json ?? "{}");
    }

    /// <summary>Collects the ordered ID batches from the browser into a set of liked tracks</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>Identifiers of tracks liked by the current account</returns>
    public async Task<HashSet<long>> GetLikedIdsAsync(CancellationToken token = default) =>
        (await RequestAsync(new(Guid.NewGuid().ToString("N"), "liked-ids"), token)).Ids?.ToHashSet() ?? [];

    /// <inheritdoc/>
    public Task<BrowserRequestEvent> SendAudioAsync(BrowserAudioCommand command, CancellationToken token = default) =>
        RequestAsync(new(Guid.NewGuid().ToString("N"), "audio", Audio: command), token);

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The browser response is missing or malformed</exception>
    public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "api-get", Url: uri.AbsoluteUri), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidDataException">The upload response is invalid</exception>
    public async Task<JsonDocument> UploadStepAsync(long owner, StudioUploadRequest step, CancellationToken token)
    {
        var result = await RequestAsync(new BrowserRequestCommand(Guid.NewGuid().ToString("N"), "studio-upload", UserId: owner)
            { Studio = step }, token).ConfigureAwait(false);
        return JsonDocument.Parse(result.Json ?? throw new InvalidDataException());
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The browser response is missing or malformed</exception>
    public async Task<JsonDocument> ReadArtistInsightsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "artist-insights"), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The track response is missing or malformed</exception>
    public async Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "track-read", Detail: request), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.trackPage.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The browser response is missing or malformed</exception>
    public async Task<JsonDocument> WriteCommentAsync(CommentWriteRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "comment-write", Comment: request), cancellationToken);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    /// <exception cref="SoundCloudException">The conversation is missing or invalid</exception>
    public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "chat", Chat: request), cancellationToken);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("soundcloud.chat.missingConversation"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.chat.invalidConversation")); }
    }

    private Task<BrowserRequestEvent> RequestAsync(BrowserRequestCommand command, CancellationToken token)
    {
        if (!command.IsValid()) throw new ArgumentException(UiText.Get("browser.command.invalid"));
        var web = embedded ?? throw new InvalidOperationException(UiText.Get("browser.status.notOpen"));
        return requestLog.RunAsync(command, "embedded-browser", () => RequestEmbeddedAsync(web, command, token));
    }

    private async Task<BrowserRequestEvent> RequestEmbeddedAsync(EmbeddedWebWorker web, BrowserRequestCommand command, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var ordered = command.Operation != "audio";
        if (ordered) await requests.WaitAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            var result = await web.RequestAsync(command, timeout.Token).ConfigureAwait(false);
            ApplyVerifiedProfile(command, result);
            if (result.Status is >= 200 and < 300) return result;
            if (result.Status == 401) throw RequestUnauthorized(result);
            throw new SoundCloudException(result.Status switch
            {
                403 => UiText.Get("soundcloud.browser.actionRejected"),
                429 => UiText.Get("soundcloud.request.rateLimited"),
                _ => UiText.Get("browser.action.unconfirmed")
            }, result.Status);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            // WaitAsync can finish before a cancellation callback runs. Retire a
            // pending write before admitting another command to the same page.
            if (BrowserOperationPolicy.IsWrite(command)) await web.ResetAsync().ConfigureAwait(false);
            else await web.CancelReadAsync(command.Id).ConfigureAwait(false);
            throw;
        }
        finally { if (ordered) requests.Release(); }
    }

    internal static SoundCloudException BrowserBlocked() => new(
        UiText.Get("soundcloud.browser.restrictedRetry"), 403)
        { ChallengeKind = SoundCloudChallengeKind.HardBlock };

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (sync)
        {
            if (lifetime.IsCancellationRequested) return;
            lifetime.Cancel();
            if (embedded != null) embeddedClosing = embedded.DisposeAsync().AsTask();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await embeddedClosing.ConfigureAwait(false);
    }
}
