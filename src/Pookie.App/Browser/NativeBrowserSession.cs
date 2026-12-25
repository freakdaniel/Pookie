using Pookie.Localization;
using Pookie.App.Diagnostics;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Pookie.SoundCloud;
using Pookie.Logging;

namespace Pookie.App.Browser;

// One live website per account. Secrets travel through stdin, never through argv or logs.
internal sealed class NativeBrowserSession(WebSession account, string? fixtureUri = null, string? profilePath = null) : IDisposable, IAsyncDisposable, ISoundCloudBrowserTransport, ISoundCloudSessionVerifier, ISoundCloudPlaybackContinuation, IBrowserAudioSession
{
    /// <inheritdoc/>
    public SoundCloudTransportCapabilities Capabilities => SoundCloudTransportCapabilities.All & ~SoundCloudTransportCapabilities.SystemPlaylistPrivacy;
    // A token rotation must preserve the identity used by in-flight UI operations.
    private WebSession account = account.SessionId == null ? account with { SessionId = Guid.NewGuid().ToString("N") } : account;
    private readonly BrowserRequestLog requestLog = new();
    private readonly SemaphoreSlim requests = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Lock sync = new();
    private Worker? worker;
    private long requestNumber;
    private readonly List<Worker> workers = [];
    private EmbeddedWebWorker? embedded;
    private Task embeddedClosing = Task.CompletedTask;
    internal EmbeddedWebWorker? Embedded => embedded;
    internal void UseEmbedded(EmbeddedWebWorker value)
    {
        value.UpdateAccount(Account);
        embedded = value;
        value.Changed += BrowserChanged;
    }
    public event Action<BrowserRequestEvent>? Changed;
    /// <summary>Returns the current session snapshot under the session lock.</summary>
    public WebSession Account { get { lock (sync) return account; } }

    /// <summary>Propagates an updated snapshot to the active worker.</summary>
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
            worker?.UpdateAccount(updated);
            embedded?.UpdateAccount(updated);
        }
        Changed?.Invoke(new("session") { Session = updated });
    }

    private void BrowserChanged(BrowserRequestEvent message)
    {
        requestLog.Observe(message, embedded?.DiagnosticInstance ?? "child-process");
        if (message.Kind == "session" && message.Session?.IsValid() == true)
            lock (sync) account = message.Session;
        if (message.Kind == "protection-session" && message.DataDomeClientId is { } value)
            lock (sync) account.UpdateDataDomeClientId(value);
        Changed?.Invoke(message);
    }

    /// <summary>Requests the website profile and rejects an unexpected account change.</summary>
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

    /// <summary>Collects the ordered ID batches from the browser into a set of liked tracks.</summary>
    public async Task<HashSet<long>> GetLikedIdsAsync(CancellationToken token = default) =>
        (await RequestAsync(new(Guid.NewGuid().ToString("N"), "liked-ids"), token)).Ids?.ToHashSet() ?? [];

    /// <inheritdoc/>
    public Task<BrowserRequestEvent> SendAudioAsync(BrowserAudioCommand command, CancellationToken token = default) =>
        RequestAsync(new(Guid.NewGuid().ToString("N"), "audio", Audio: command), token);

    /// <inheritdoc/>
    public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "api-get", Url: uri.AbsoluteUri), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    public async Task<JsonDocument> ReadArtistInsightsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "artist-insights"), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    public async Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "track-read", Detail: request), cancellationToken).ConfigureAwait(false);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.trackPage.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    public async Task<JsonDocument> WriteCommentAsync(CommentWriteRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "comment-write", Comment: request), cancellationToken);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("browser.response.missing"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.response.invalidJson")); }
    }

    /// <inheritdoc/>
    public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync(new(Guid.NewGuid().ToString("N"), "chat", Chat: request), cancellationToken);
        try { return JsonDocument.Parse(result.Json ?? throw new SoundCloudException(UiText.Get("soundcloud.chat.missingConversation"))); }
        catch (JsonException) { throw new SoundCloudException(UiText.Get("soundcloud.chat.invalidConversation")); }
    }

    private Task<BrowserRequestEvent> RequestAsync(BrowserRequestCommand command, CancellationToken token)
    {
        if (!command.IsValid()) throw new ArgumentException(UiText.Get("browser.command.invalid"));
        return requestLog.RunAsync(command, embedded != null ? "embedded-browser" : "browser-process",
            () => RequestCoreAsync(command, token));
    }

    private async Task<BrowserRequestEvent> RequestCoreAsync(BrowserRequestCommand command, CancellationToken token)
    {
        if (embedded is { } web) return await RequestEmbeddedAsync(web, command, token).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var stage = $"browser.request.{Interlocked.Increment(ref requestNumber)}.{command.Operation}" +
            (command.Chat is { } chat ? $".{chat.Kind}" : "");
        var ordered = command.Operation != "audio";
        if (ordered) await StartupLog.RunAsync(stage + ".queue", () => requests.WaitAsync(timeout.Token)).ConfigureAwait(false);
        try
        {
            Worker? stoppedWorker;
            lock (sync) stoppedWorker = worker is { Stopped: true } ? worker : null;
            if (stoppedWorker != null) await stoppedWorker.Completion.WaitAsync(timeout.Token).ConfigureAwait(false);
            Worker current;
            lock (sync)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                if (worker == null || worker.Stopped)
                {
                    worker = StartupLog.Run("browser.worker-start", () => new Worker(account, fixtureUri, profilePath, BrowserChanged));
                    workers.RemoveAll(item => item.Completion.IsCompleted);
                    workers.Add(worker);
                }
                current = worker;
            }
            // Writes cannot survive cancellation and replay later. Reads cancel only
            // their fetch, preserving the website and its device-check state.
            var write = BrowserOperationPolicy.IsWrite(command);
            using var cancellation = write ? timeout.Token.Register(current.Abort) : default;
            try
            {
                await (ordered ? StartupLog.RunAsync(stage + ".site-ready", () => current.Ready.Task.WaitAsync(timeout.Token))
                    : current.Ready.Task.WaitAsync(timeout.Token)).ConfigureAwait(false);
                if (current.Blocked && (command.Operation != "audio" || command.Audio?.Action == "start")) throw BrowserBlocked();
                var response = new TaskCompletionSource<BrowserRequestEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
                current.Pending[command.Id] = response;
                try
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    await (ordered ? StartupLog.RunAsync(stage + ".send", () => current.SendAsync(command, timeout.Token))
                        : current.SendAsync(command, timeout.Token)).ConfigureAwait(false);
                    using var readCancellation = !write
                        ? timeout.Token.Register(() => _ = current.CancelReadAsync(command.Id)) : default;
                    var result = await (ordered ? StartupLog.RunAsync(stage + ".response", () => response.Task.WaitAsync(timeout.Token))
                        : response.Task.WaitAsync(timeout.Token)).ConfigureAwait(false);
                    if (ordered) StartupLog.HttpStatus(stage, result.Status);
                    ApplyVerifiedProfile(command, result);
                    if (result.Status is >= 200 and < 300) return result;
                    throw result.Status switch
                    {
                        401 => RequestUnauthorized(result),
                        403 when current.Blocked => BrowserBlocked(),
                        403 => new SoundCloudException(UiText.Get("soundcloud.browser.requestRejected"), 403),
                        404 => new SoundCloudException(UiText.Get("soundcloud.track.notFound"), 404),
                        429 => new SoundCloudException(UiText.Get("soundcloud.request.rateLimited"), 429),
                        0 => new SoundCloudException(UiText.Get("browser.request.incomplete")),
                        _ => new SoundCloudException(UiText.Format("soundcloud.action.httpError", result.Status), result.Status)
                    };
                }
                finally { current.Pending.TryRemove(command.Id, out _); }
            }
            catch (OperationCanceledException) when (write && timeout.IsCancellationRequested)
            {
                // WaitAsync can complete before the registered cancellation callback runs.
                // Stop the worker before the next command can reuse a cancelled write's queue.
                current.Abort();
                throw;
            }
        }
        finally { if (ordered) requests.Release(); }
    }

    private async Task<BrowserRequestEvent> RequestEmbeddedAsync(EmbeddedWebWorker web, BrowserRequestCommand command, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var ordered = command.Operation != "audio";
        if (ordered) await requests.WaitAsync(timeout.Token).ConfigureAwait(false);
        var write = BrowserOperationPolicy.IsWrite(command);
        try
        {
            using var cancellation = timeout.Token.Register(() =>
            {
                if (write) _ = web.ResetAsync(); else _ = web.CancelReadAsync(command.Id);
            });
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
            foreach (var item in workers) item.Stop();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        Worker[] all;
        lock (sync) all = workers.ToArray();
        foreach (var item in all) await item.DisposeAsync().ConfigureAwait(false);
        await embeddedClosing.ConfigureAwait(false);
    }

    /// <summary>Runs the browser API worker in a dedicated child process.</summary>
    public static int RunChild(string handle, string profile, string? fixture)
    {
        StartupLog.UseChildOutput();
        StartupLog.Event("browser.child-start");
        try
        {
            ValidateFixture(fixture);
            // Keep native browser initialization on the entry STA/GTK thread.
            var line = Console.In.ReadLine();
            if (line is not { Length: > 0 and <= 10000 }) return 2;
            var session = JsonSerializer.Deserialize(line, SoundCloudJson.Default.WebSession);
            if (session?.IsValid() != true) return 2;
            using var pipe = new AnonymousPipeClientStream(PipeDirection.Out, handle);
            StartupLog.Event("browser.child-input-ready");
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            void Received(BrowserRequestEvent message) => writer.WriteLine(JsonSerializer.Serialize(message, SoundCloudJson.Default.BrowserRequestEvent));
#if POOKIE_NATIVE_AOT
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Native AOT uses the in-window browser; standalone InfiniFrame diagnostic workers require the managed build.");
            WebKitLoginWindow.RunRequests(session, Received, profile, fixture);
#else
            if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("POOKIE_LOGIN_ENGINE") != "infiniframe")
                WebKitLoginWindow.RunRequests(session, Received, profile, fixture);
            else InfiniFrameLoginWindow.RunRequests(session, Received, profile, fixture);
#endif
            return 0;
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.Browser", "Браузерный процесс завершился с ошибкой", error);
            return 2;
        }
    }

    private static void ValidateFixture(string? fixture)
    {
        if (fixture != null && (!Uri.TryCreate(fixture, UriKind.Absolute, out var uri) || !uri.IsLoopback || uri.Scheme != "http" || uri.UserInfo != ""))
            throw new ArgumentException(UiText.Get("auth.test.webViewLocalOnly"));
    }

    private sealed class Worker : IAsyncDisposable
    {
        public readonly Process Process;
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentDictionary<string, TaskCompletionSource<BrowserRequestEvent>> Pending = new();
        public readonly Task Completion;
        private WebSession account;
        private readonly BrowserProtectionStore protection;
        private readonly SemaphoreSlim input = new(1, 1);
        private readonly Lock writeState = new();
        private readonly TaskCompletionSource writersDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task closingInput = Task.CompletedTask;
        private int writers;
        private int stopped;
        private int blocked;
        /// <summary>Indicates whether the browser worker has shut down.</summary>
        public bool Stopped => Volatile.Read(ref stopped) != 0;
        /// <summary>Indicates whether the website denied access for this worker.</summary>
        public bool Blocked => Volatile.Read(ref blocked) != 0;

        public Worker(WebSession account, string? fixture, string? profilePath, Action<BrowserRequestEvent> changed)
        {
            StartupLog.EnsureInitialized();
            ValidateFixture(fixture);
            if (!account.IsValid()) throw new ArgumentException(UiText.Get("auth.session.invalid"));
            var profile = StartupLog.Run("browser.profile-open", () => BrowserProfile.Open(fixture, profilePath));
            this.account = account;
            AnonymousPipeServerStream? pipe = null;
            try
            {
                protection = new BrowserProtectionStore(profile.Path);
                // The persistent native profile restores website state with its
                // original attributes. A .NET token snapshot must never seed it.
                pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
                var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException(UiText.Get("startup.executableMissing")))
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
                    start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, typeof(NativeBrowserSession).Assembly.GetName().Name + ".dll"));
                foreach (var argument in new[] { "--web-requests", pipe.GetClientHandleAsString(), "--login-profile", profile.Path }) start.ArgumentList.Add(argument);
                if (fixture != null) { start.ArgumentList.Add("--login-fixture"); start.ArgumentList.Add(fixture); }
                AppLog.ConfigureChild(start);
                Process = StartupLog.Run("browser.process-start", () => Process.Start(start) ?? throw new InvalidOperationException(UiText.Get("browser.webView.startFailed")));
                pipe.DisposeLocalCopyOfClientHandle();
                Process.StandardInput.WriteLine(JsonSerializer.Serialize(account.BrowserSnapshot(), SoundCloudJson.Default.WebSession));
                Process.StandardInput.Flush();
                Completion = ReadAsync(pipe, profile, changed);
            }
            catch
            {
                using (profile)
                using (pipe)
                using (input)
                using (Process)
                {
                    try { if (Process is { HasExited: false }) Process.Kill(entireProcessTree: true); }
                    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        StartupLog.Event("browser.operation-unavailable");
                    }
                }
                throw;
            }
        }

        /// <summary>Sends one correlated command to the active browser host.</summary>
        public async Task SendAsync(BrowserRequestCommand command, CancellationToken token)
        {
            lock (writeState)
            {
                ObjectDisposedException.ThrowIf(Stopped, this);
                writers++;
            }

            var entered = false;
            try
            {
                await input.WaitAsync(token).ConfigureAwait(false);
                entered = true;
                ObjectDisposedException.ThrowIf(Stopped, this);
                token.ThrowIfCancellationRequested();
                var update = new BrowserRequestCommand(Guid.NewGuid().ToString("N"), "session-update", Session: Volatile.Read(ref account).BrowserSnapshot());
                await Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(update, SoundCloudJson.Default.BrowserRequestCommand)).ConfigureAwait(false);
                // A line must be written atomically; cancel via the next command.
                await Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(command, SoundCloudJson.Default.BrowserRequestCommand)).ConfigureAwait(false);
                await Process.StandardInput.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (entered) input.Release();
                lock (writeState)
                    if (--writers == 0 && Stopped) writersDrained.TrySetResult();
            }
        }

        /// <summary>Forwards new account state to the existing host.</summary>
        public void UpdateAccount(WebSession updated) => Volatile.Write(ref account, updated);

        /// <summary>Cancels the pending read identified by its request ID.</summary>
        public async Task CancelReadAsync(string id)
        {
            try { await SendAsync(new(id, "cancel"), CancellationToken.None).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { StartupLog.Event("browser.channel-closed"); }
        }

        /// <summary>Interrupts the current worker and pending operations.</summary>
        public void Abort()
        {
            // Cancelled writes must not survive long enough to replay after a challenge.
            BeginStop(graceful: false);
            try { if (!Process.HasExited) Process.Kill(entireProcessTree: true); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { StartupLog.Event("browser.process-unavailable"); }
        }

        /// <summary>Stops the worker and releases pending waiters.</summary>
        public void Stop()
        {
            if (BeginStop(graceful: true)) _ = KillIfStillRunningAsync();
        }

        private bool BeginStop(bool graceful)
        {
            lock (writeState)
            {
                if (Stopped) return false;
                Volatile.Write(ref stopped, 1);
                if (writers == 0) writersDrained.TrySetResult();
                closingInput = graceful ? CloseInputAsync() : writersDrained.Task;
                return true;
            }
        }

        private async Task CloseInputAsync()
        {
            // EOF lets the WebView persist its storage. Never close the pipe mid-command.
            await writersDrained.Task.ConfigureAwait(false);
            try { Process.StandardInput.Close(); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { StartupLog.Event("browser.channel-closed"); }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            Stop();
            return new(Completion);
        }

        private async Task KillIfStillRunningAsync()
        {
            try
            {
                await Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                try { if (!Process.HasExited) Process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { StartupLog.Event("browser.process-unavailable"); }
            }
            catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { StartupLog.Event("browser.disposed"); }
        }

        private async Task ReadAsync(AnonymousPipeServerStream pipe, BrowserProfile profile, Action<BrowserRequestEvent> changed)
        {
            var batches = new Dictionary<string, List<long>>();
            var bodies = new Dictionary<string, (StringBuilder Text, int Next)>();
            var stdout = DrainAsync(Process.StandardOutput, Process.Id);
            var stderr = DrainAsync(Process.StandardError);
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (line.Length > 10000) continue;
                    var message = JsonSerializer.Deserialize(line, SoundCloudJson.Default.BrowserRequestEvent);
                    if (message == null) continue;
                    if (message.Kind == "session" && message.Session?.IsValid() == true) { account = message.Session; changed(message); }
                    if (message.Kind == "protection-session" && message.DataDomeClientId is { } value)
                        protection.Save(account, value);
                    if (message.Kind == "ready") { StartupLog.Event("browser.site-ready"); Ready.TrySetResult(); }
                    StartupLog.BrowserChallenge(message);
                    if (message.Kind == "blocked")
                    {
                        Interlocked.Exchange(ref blocked, 1);
                        Ready.TrySetException(BrowserBlocked());
                    }
                    if (message.Kind == "ids" && Pending.ContainsKey(message.RequestId) && message.Ids is { } ids)
                    {
                        if (!batches.TryGetValue(message.RequestId, out var batch)) batches[message.RequestId] = batch = [];
                        if (batch.Count + ids.Length > 100000) throw new IOException("Too many IDs");
                        batch.AddRange(ids);
                    }
                    // Discard partial responses from cancelled reads before allocating more.
                    foreach (var id in bodies.Keys.Where(id => !Pending.ContainsKey(id)).ToArray()) bodies.Remove(id);
                    foreach (var id in batches.Keys.Where(id => !Pending.ContainsKey(id)).ToArray()) batches.Remove(id);
                    if (message.Kind == "json-chunk" && Pending.ContainsKey(message.RequestId))
                    {
                        if (!bodies.TryGetValue(message.RequestId, out var body)) body = (new StringBuilder(), 0);
                        if (message.ChunkIndex != body.Next || message.Chunk is not { Length: > 0 and <= 1024 } ||
                            body.Text.Length + message.Chunk.Length > 2 * 1024 * 1024 || body.Next >= 4096)
                            throw new IOException("Invalid browser response chunks");
                        body.Text.Append(message.Chunk);
                        bodies[message.RequestId] = (body.Text, body.Next + 1);
                    }
                    if (message.Kind == "complete" && Pending.TryGetValue(message.RequestId, out var pending))
                    {
                        if (batches.Remove(message.RequestId, out var collected)) message = message with { Ids = collected.ToArray() };
                        if (bodies.Remove(message.RequestId, out var body)) message = message with { Json = body.Text.ToString() };
                        pending.TrySetResult(message);
                    }
                    if (message.Kind is "checking" or "blocked" or "passed" or "challenge-error" or "protection-session" or "audio-state" or "request-trace" or "ready" or "pass-ignored")
                        try { changed(message); } catch (InvalidOperationException) { StartupLog.Event("browser.operation-unavailable"); }
                }
            }
            catch (Exception error) when (error is IOException or JsonException or ObjectDisposedException) { StartupLog.Event("browser.disposed"); }
            finally
            {
                Stop();
                var error = new InvalidOperationException(UiText.Get("browser.window.reopen"));
                Ready.TrySetException(error);
                foreach (var pending in Pending.Values) pending.TrySetException(error);
                try
                {
                    try { changed(new("audio-closed")); }
                    finally
                    {
                        await Process.WaitForExitAsync().ConfigureAwait(false);
                        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
                    }
                }
                finally
                {
                    using (profile)
                    using (Process)
                    using (input)
                        await closingInput.ConfigureAwait(false);
                }
            }
        }

        private static async Task DrainAsync(StreamReader reader, int? childPid = null)
        {
            var buffer = new char[2048];
            var line = new StringBuilder();
            int count;
            while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) != 0)
            {
                if (childPid == null) continue;
                for (var index = 0; index < count; index++)
                {
                    var character = buffer[index];
                    if (character == '\n')
                    {
                        StartupLog.ForwardChild(line.ToString().TrimEnd('\r'), childPid.Value);
                        line.Clear();
                    }
                    else if (line.Length < 4096) line.Append(character);
                }
            }
        }
    }
}
