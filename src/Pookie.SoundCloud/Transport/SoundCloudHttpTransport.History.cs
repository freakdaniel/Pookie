using Pookie.Localization;

namespace Pookie.SoundCloud;

public sealed partial class SoundCloudHttpTransport
{
    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The playback context is invalid</exception>
    public async Task RecordPlaybackAsync(long trackId, string? contextUrn = null, CancellationToken cancellationToken = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = cancellation.Token;
        ValidateId(trackId);
        if (!BrowserRequestCommand.IsHistoryContextUrn(contextUrn)) throw new ArgumentException(UiText.Get("history.invalidContext"));
        var account = Account();
        var trace = Operation.Begin();
        PlaybackReport report;
        long userId;
        try
        {
            userId = await UserIdAsync(token).ConfigureAwait(false);
            using var metadata = await GetJsonAsync(Api($"/tracks/{trackId}"), token).ConfigureAwait(false);
            report = PlaybackReport.FromTrack(metadata.RootElement, trackId);
            using var accepted = await ExecuteAsync(HttpMethod.Post, Api("/me/play-history"),
                PlaybackReport.History(trackId, contextUrn), null, token, expectJson: false, expectedAccount: account, operation: trace).ConfigureAwait(false);
        }
        catch (SoundCloudException error) when (CanResume(error) && verification != null)
        {
            await ResumeAsync(verification.RecordPlaybackAsync, "/me/play-history").ConfigureAwait(false);
            return;
        }

        // The history entry was acknowledged. Only the play event may be retried.
        try
        {
            using var result = await ExecuteAsync(HttpMethod.Post, Api("/me"), null, null, token,
                expectJson: false, expectedAccount: account, operation: trace,
                sessionBody: current => report.Event(contextUrn, new(userId, playbackSession, current, clock))).ConfigureAwait(false);
        }
        catch (SoundCloudException error) when (CanResume(error) && verification is ISoundCloudPlaybackContinuation continuation)
        {
            await ResumeAsync(continuation.CompletePlaybackAsync, "/me").ConfigureAwait(false);
        }

        static bool CanResume(SoundCloudException error) => error.RequiresBrowserVerification &&
            error.ChallengeKind != SoundCloudChallengeKind.HardBlock;

        async Task ResumeAsync(Func<long, string?, CancellationToken, Task> resume, string path)
        {
            await recovery.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                if (!account.Equals(Account())) throw new SoundCloudException(UiText.Get("auth.session.changed"));
                ReportRecovery(trace, "POST", path, SoundCloudRecoveryStage.BrowserOperation);
                await resume(trackId, contextUrn, token).ConfigureAwait(false);
                ReportRecovery(trace, "POST", path, SoundCloudRecoveryStage.BrowserCompleted);
            }
            catch (OperationCanceledException) { ReportRecovery(trace, "POST", path, SoundCloudRecoveryStage.Cancelled); throw; }
            catch { ReportRecovery(trace, "POST", path, SoundCloudRecoveryStage.Failed); throw; }
            finally { recovery.Release(); }
        }
    }
}
