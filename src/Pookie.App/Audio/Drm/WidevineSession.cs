using Pookie.Localization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Pookie.Audio;

// A temporary licensed session. License bytes go straight into the CDM, not a key extractor.
internal sealed class WidevineSession : IDisposable
{
    private readonly NativeWidevine handle;
    private readonly HttpClient http;
    private readonly Func<HttpRequestMessage> createLicenseRequest;
    private readonly Action<string>? reportVerification;
    private uint promise;
    private bool licensed;

    private WidevineSession(NativeWidevine handle, HttpClient http, Func<HttpRequestMessage> createLicenseRequest, Action<string>? reportVerification)
    {
        this.handle = handle;
        this.http = http;
        this.createLicenseRequest = createLicenseRequest;
        this.reportVerification = reportVerification;
    }

    /// <summary>Initializes a temporary licensed playback session</summary>
    /// <param name="http">Client used for network requests</param>
    /// <param name="authorization">License authorization token</param>
    /// <param name="initData">Initialization data from the media container</param>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <param name="serverCertificate">Optional server certificate</param>
    /// <returns>Initialized playback session</returns>
    /// <exception cref="DrmPlaybackException">License authorization is missing</exception>
    public static Task<WidevineSession> OpenAsync(HttpClient http, string authorization, byte[] initData, CancellationToken token, byte[]? serverCertificate = null)
    {
        if (authorization is not { Length: > 0 and <= 16384 } || authorization.Any(c => c < 32 || c == 127))
            throw new DrmPlaybackException(UiText.Get("drm.license.authorizationMissing"));
        // Endpoint and public website application id verified in SoundCloud's player.
        var uri = new Uri("https://license.media-streaming.soundcloud.cloud/playback/widevine?license_token=" + Uri.EscapeDataString(authorization));
        return OpenAsync(http, initData, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, uri);
            request.Headers.Referrer = new("https://soundcloud.com/");
            request.Headers.TryAddWithoutValidation("Origin", "https://soundcloud.com");
            request.Headers.TryAddWithoutValidation("X-SC-Application-Id", "46941");
            return request;
        }, token, serverCertificate);
    }

    internal static async Task<WidevineSession> OpenAsync(HttpClient http, byte[] initData,
        Func<HttpRequestMessage> createLicenseRequest, CancellationToken token, byte[]? serverCertificate = null, Action<string>? reportVerification = null)
    {
        var library = await WidevineRuntime.GetAsync(token);
        Pookie.Logging.AppLog.For("Pookie.Audio.Drm").Debug("Модуль Widevine CDM: {CdmPath}", library);
        NativeWidevine handle;
        try { handle = new(library); }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { throw new DrmPlaybackException(UiText.Get("drm.widevine.installationInvalid")); }
        var result = new WidevineSession(handle, http, createLicenseRequest, reportVerification);
        try
        {
            var initialized = await result.NextAsync(token);
            if (initialized.Kind != 1 || initialized.Code != 0) throw new DrmPlaybackException(UiText.Get("drm.widevine.nativeInitFailed"));
            if (serverCertificate != null)
            {
                handle.SetServerCertificate(++result.promise, serverCertificate);
                var installed = await result.NextAsync(token);
                if (installed.Kind != 3 || installed.Promise != result.promise || installed.Code != 0)
                    throw new DrmPlaybackException(UiText.Get("drm.widevine.certificateRejected"));
                Pookie.Logging.AppLog.For("Pookie.Audio.Drm").Debug("Widevine принял сертификат сервера");
            }
            handle.Begin(++result.promise, initData);
            await result.LicenseAsync(token);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    private async Task LicenseAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var exchanges = 0;
        while (true)
        {
            var message = await NextAsync(timeout.Token);
            if (message.Kind == 4) throw new DrmPlaybackException(UiText.Get("drm.widevine.licenseChangeRejected"));
            if (message.Kind == 5 && message.Code == 0) { licensed = true; return; }
            if (message.Kind != 2) continue;
            if (++exchanges > 8 || message.Code is not (0 or 1)) throw new DrmPlaybackException(UiText.Get("drm.widevine.unsupportedExchange"));
            await SendLicenseAsync(message.Payload, timeout.Token);
        }
    }

    private async Task SendLicenseAsync(byte[] challenge, CancellationToken token)
    {
        try
        {
            using var request = createLicenseRequest();
            request.Content = new ByteArrayContent(challenge);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
                throw new DrmPlaybackException(UiText.Format("drm.license.httpError", (int)response.StatusCode) + await DrmLicenseFailure.ReadAsync(response, token));
            var license = await HttpRangeStream.ReadBoundedAsync(response.Content, 2 * 1024 * 1024, token);
            try
            {
                var diagnostics = Environment.GetEnvironmentVariable("POOKIE_DRM_DIAGNOSTICS") == "1";
                if ((diagnostics || reportVerification != null) && WidevineVerificationStatus.Read(license) is { } verification)
                {
                    reportVerification?.Invoke(verification);
                    if (diagnostics) Pookie.Logging.AppLog.For("Pookie.Audio.Drm").Debug("Статус проверки Widevine из ответа сервера: {VerificationStatus}", verification);
                }
                handle.Update(++promise, license);
            }
            finally { CryptographicOperations.ZeroMemory(license); }
        }
        finally { CryptographicOperations.ZeroMemory(challenge); }
    }

    /// <summary>Requests renewal of the current licensed playback session</summary>
    /// <param name="token">Signals cancellation of the operation</param>
    /// <returns>A task that completes after the session is renewed</returns>
    /// <exception cref="DrmPlaybackException">Renewal is unsupported or the playback rights have expired or are restricted</exception>
    public async Task RenewAsync(CancellationToken token)
    {
        while (TryNext(out var message))
        {
            if (message.Kind == 2)
            {
                if (message.Code is not (0 or 1)) throw new DrmPlaybackException(UiText.Get("drm.widevine.renewalUnsupported"));
                licensed = false;
                await SendLicenseAsync(message.Payload, token);
                await LicenseAsync(token);
            }
            else if (message.Kind == 4 || message.Kind == 6)
                throw new DrmPlaybackException(UiText.Get("drm.widevine.expiredOrRestricted"));
        }
    }

    /// <summary>Processes the current media sample through the licensed session</summary>
    /// <param name="data">Sample bytes to process</param>
    /// <param name="kid">Sample key identifier</param>
    /// <param name="iv">Sample initialization vector</param>
    /// <param name="subsamples">Clear and encrypted ranges within the sample</param>
    /// <returns>Decoded sample payload</returns>
    /// <exception cref="DrmPlaybackException">The session has no usable license</exception>
    public byte[] Decrypt(byte[] data, byte[] kid, byte[] iv, CencSubsample[] subsamples)
    {
        if (!licensed) throw new DrmPlaybackException(UiText.Get("drm.widevine.licenseMissing"));
        return handle.Decrypt(data, kid, iv, subsamples);
    }

    private async Task<CdmEvent> NextAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (TryNext(out var result)) return result;
            await Task.Delay(10, timeout.Token);
        }
    }

    private bool TryNext(out CdmEvent result)
    {
        return handle.TryPoll(out result);
    }

    /// <inheritdoc/>
    public void Dispose() => handle.Dispose();
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CencSubsample(uint ClearBytes, uint CipherBytes);
