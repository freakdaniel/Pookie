using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    internal void StartWebChallengeVerification(string root, string profile, Action<int> solve, Func<int, int> calls, Func<int> documents,
        Action expireDuringUse) => _runtime.Run(async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            while (_startupView.Splash.IsVisible) await WaitForLoginFrameAsync().WaitAsync(timeout.Token);
            _options.Preferences = _options.Preferences with { ChatBackgroundRefresh = false };
            var account = new WebSession("fixture", "fixture-expired", "Test") { VerifiedUserId = 42 };
            var connected = new NativeBrowserSession(Window, account, root + "/", profile);
            var worker = connected.Embedded!;
            _account.AttachBrowser(connected, useNativeHttp: false);
            _identity.User = await connected.GetMeAsync(timeout.Token); _identity.SignedIn.Value = true;
            if (_identity.User.Id != 42 || connected.Account.AccessToken != "fixture-token")
                throw new InvalidOperationException("The saved account was not renewed from the existing website profile.");
            await _account.ShowWorkspaceAsync();
            _social.LikedIdsReady = true;
            _playbackState.CurrentTrack = new() { Id = 17, Title = "Local slider like" }; _social.UpdateLikeState();
            var like = _social.ToggleTrackLikeAsync(_playbackState.CurrentTrack);
            if (!_social.IsLiked.Value || _social.LikedIds.Contains(17)) throw new InvalidOperationException("Like was not selected before web verification.");
            await VisibleAsync(like);
            var original = worker.View;
            if (!_identity.Workspace.IsVisible || _account.LoginView.Root.IsVisible || _account.EmbeddedLogin != original || documents() != 1 || calls(17) != 1)
                throw new InvalidOperationException("The slider did not present the existing website in the workspace overlay.");
            if (!_social.IsLiked.Value) throw new InvalidOperationException("The slider erased the optimistic like.");
            CaptureUiPreview("web-slider-overlay");
            solve(17); await like;
            await ClosedAsync();
            if (calls(17) != 2 || !ReferenceEquals(original, worker.View)) throw new InvalidOperationException("The verified action was duplicated or the browser replaced.");
            await _social.ToggleTrackLikeAsync(_playbackState.CurrentTrack);
            if (calls(17) != 3 || documents() != 1) throw new InvalidOperationException("The following action lost its live website session.");
            Console.WriteLine("WEB_SLIDER_EMBEDDED_OK: existing in-app website, one rejected request and one confirmed retry, subsequent web action, no extra profile or navigation");
            _playbackState.CurrentTrack = new() { Id = 18, Title = "Local canceled like" }; _social.UpdateLikeState();
            var canceled = _social.ToggleTrackLikeAsync(_playbackState.CurrentTrack);
            await VisibleAsync(canceled); _account.CancelEmbeddedBrowser();
            var stopped = false;
            try { await canceled; }
            catch (OperationCanceledException) { stopped = true; }
            await ClosedAsync(); solve(18);
            if (!stopped || calls(18) != 1 || _social.IsLiked.Value || _social.LikedIds.Contains(18)) throw new InvalidOperationException("A dismissed slider did not stop and roll back the pending write.");
            await _runtime.Api.SetLikedAsync(42, 21, true, timeout.Token);
            if (calls(21) != 1 || documents() != 2) throw new InvalidOperationException("The website did not recover after cancellation.");
            await _runtime.Api.SetLikedAsync(42, 19, true, timeout.Token);
            if (calls(19) != 2 || _account.EmbeddedLoginDialog.IsOpen) throw new InvalidOperationException("The invisible check opened an interactive modal or failed to resume.");
            _playbackState.CurrentTrack = new() { Id = 22, Title = "Local rejected like after slider" }; _social.UpdateLikeState();
            var rejected = _social.ToggleTrackLikeAsync(_playbackState.CurrentTrack);
            await VisibleAsync(rejected);
            if (!_social.IsLiked.Value) throw new InvalidOperationException("Interactive verification did not retain the selected heart.");
            solve(22);
            var rolledBack = false;
            try { await rejected; }
            catch (SoundCloudException error) when (error.StatusCode == 429) { rolledBack = true; }
            await ClosedAsync();
            if (!rolledBack || _social.IsLiked.Value || _social.LikedIds.Contains(22) || calls(22) != 2)
                throw new InvalidOperationException("Rejection after passing the slider did not roll back exactly once.");
            Console.WriteLine("WEB_OPTIMISTIC_LIKE_OK: selected before/during slider; passing retains success, rejection after passing rolls back, closing rolls back cancellation");
            var blocked = false;
            try { await _runtime.Api.SetLikedAsync(42, 20, true, timeout.Token); }
            catch (SoundCloudException error) when (error.StatusCode == 403 && error.ChallengeKind == SoundCloudChallengeKind.HardBlock) { blocked = true; }
            if (!blocked || calls(20) != 1 || _account.EmbeddedLoginDialog.IsOpen) throw new InvalidOperationException("Hard block replayed a write or opened a slider.");
            Console.WriteLine("WEB_SLIDER_CANCEL_OK: close cancels the pending write; next request restores the same profile; invisible checks stay hidden and hard block is terminal");

            _library.Catalog.Played(new() { Id = 31, Title = "Local history fixture" });
            var historyBlocked = false;
            try { await _library.ShowLibrarySectionAsync(Page.LibraryHistory).WaitAsync(timeout.Token); }
            catch (SoundCloudException error) when (error.ChallengeKind == SoundCloudChallengeKind.HardBlock) { historyBlocked = true; }
            if (!historyBlocked || !_libraryView.State.Retry.Value || string.IsNullOrWhiteSpace(_libraryView.State.Status.Value) ||
                _library.CollectionGrid.ItemsSource.Count != 1 || _library.CollectionGrid.ItemsSource.GetItem(0) is not LibraryItem { Track.Id: 31 } || documents() != 2)
                throw new InvalidOperationException("Blocked history did not keep local tracks and offer a retry.");
            await _library.RetryLibrarySectionAsync().WaitAsync(timeout.Token);
            if (_libraryView.State.Retry.Value || _libraryView.State.Status.Value != "" || documents() != 3 || calls(20) != 1 ||
                !_library.LibraryItems("history").Select(item => item.Track?.Id).SequenceEqual(new long?[] { 31, 32 }))
                throw new InvalidOperationException("Retrying history did not restore the read without replaying the blocked write.");
            Console.WriteLine("WEB_SESSION_RECOVERY_OK: renewed saved credentials, kept local history through a hard block, retried the read only");

            var checkedFailure = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _runtime.Run(async () =>
            {
                try { using var response = await connected.RequestChatAsync(new("list", 42), timeout.Token); }
                finally { checkedFailure.TrySetResult(); }
            });
            await checkedFailure.Task.WaitAsync(timeout.Token);
            await WaitForLoginFrameAsync().WaitAsync(timeout.Token);
            if (!_identity.SignedIn.Value || !_identity.Workspace.IsVisible || _account.LoginView.Root.IsVisible || _identity.BrowserSession != connected)
                throw new InvalidOperationException("An isolated chat rejection signed out the active account.");
            var previousAccount = connected.Account;
            var currentView = worker.View;
            expireDuringUse();
            using (await connected.RequestChatAsync(new("list", 42), timeout.Token)) { }
            if (connected.Account.AccessToken != "fixture-token-renewed" || connected.Account != previousAccount ||
                !_identity.SignedIn.Value || _account.LoginView.Root.IsVisible || worker.View != currentView || documents() != 3)
                throw new InvalidOperationException("Runtime refresh did not preserve the verified account and its existing WebView.");
            Console.WriteLine("WEB_RUNTIME_SESSION_OK: isolated chat 401 keeps the workspace; expired token rotates and resumes polling in the same WebView");

            async Task VisibleAsync(Task operation)
            {
                while (_account.EmbeddedLoginSurface?.NativeVisible != true)
                {
                    if (operation.IsCompleted) { await operation; throw new InvalidOperationException("Action finished before showing its slider."); }
                    await WaitForLoginFrameAsync().WaitAsync(timeout.Token);
                }
            }
            async Task ClosedAsync()
            {
                while (_account.EmbeddedChallenge != null) await WaitForLoginFrameAsync().WaitAsync(timeout.Token);
            }
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine(error); }
        finally
        {
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    if (_identity.BrowserSession is { } session) await session.DisposeAsync();
                    await MacEmbeddedBrowser.ClearProfileAsync(profile);
                }
            }
            finally { Window.Close(); }
        }
    });
}
