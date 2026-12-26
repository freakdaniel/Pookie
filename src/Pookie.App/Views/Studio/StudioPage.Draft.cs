using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class StudioPage
{
    private DockPanel dashboard = null!;
    private ContentControl editor = null!;
    private TextBlock draftLabel = null!;
    private bool picking;
    private readonly AnimationClock draftTransition = new(TimeSpan.FromMilliseconds(220), Easing.CubicBezier(.2, 0, 0, 1));
    internal Button DraftButton { get; private set; } = null!;
    internal StudioTrackEditor TrackEditor { get; } = new(options);
    internal StudioDraft? Draft { get; private set; }
    internal ScrollViewer? DraftScroll => editor.IsVisible ? Draft?.Scroll : null;

    private async Task UploadAsync()
    {
        if (picking || Draft is not { } draft || State is not { } state || identity.User?.Id != state.Owner.Id) return;
        var browser = runtime.Api.Transport as IStudioUploadTransport ?? identity.BrowserSession;
        if (runtime.Demo || browser == null)
        {
            draft.Error("studio.uploadFailed");
            return;
        }
        if (!await draft.SendAsync(browser, state.Owner.Id) || runtime.IsDisposed ||
            Draft != draft || identity.User?.Id != state.Owner.Id) return;
        navigation.Status.Value = UiText.Get("studio.uploadComplete");
        runtime.Run(RefreshAsync);
        nextRefresh = Environment.TickCount64 + 10000;
        if (navigation.CurrentPage.Value != Page.Studio || DesktopMotion.PrefersReducedMotion())
        {
            ClearDraft();
            return;
        }

        draftTransition.Stop();
        draftLabel.Text = UiText.Get("studio.uploadTrack");
        dashboard.Opacity = 0;
        dashboard.IsHitTestVisible = false;
        dashboard.IsVisible = true;
        draftTransition.TickCallback = t =>
        {
            editor.Opacity = 1 - t;
            dashboard.Opacity = t;
        };
        draftTransition.CompletedCallback = ClearDraft;
        draftTransition.Start();
    }

    private Task ToggleDraftAsync()
    {
        QuotaPopup.Close();
        if (Draft == null) return PickAsync();
        if (Draft.Uploaded) return Task.CompletedTask;
        ShowDraft(true);
        return Task.CompletedTask;
    }

    private async Task PickAsync(StudioTrack? replace = null)
    {
        if (picking || Draft?.Uploading == true || State is not { } state || identity.User?.Id != state.Owner.Id) return;
        var generation = navigation.NavigationGeneration;
        var draft = Draft;
        picking = true;
        DraftButton.IsEnabled = false;
        try
        {
            string[]? files;
            try
            {
                files = await FileDialog.OpenFilesAsync(new OpenFileDialogOptions
                {
                    Owner = runtime.Window, Title = UiText.Get(replace == null ? "studio.addTracks" : "studio.replace"),
                    Multiselect = replace == null,
                    Filters = [new FileFilter(UiText.Get("common.audio"), StudioAudioFile.Extensions.Select(ext => "*" + ext).ToArray())]
                }, navigation.History.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                if (IsCurrent(generation, state.Owner.Id) && draft == Draft) DraftError("files.readOrSaveFailed");
                return;
            }
            if (files is { Length: > 0 } && IsCurrent(generation, state.Owner.Id) && draft == Draft)
                await PrepareFilesAsync(files, replace);
        }
        finally
        {
            picking = false;
            if (!runtime.IsDisposed) DraftButton.IsEnabled = State != null;
        }
    }

    private void DraftError(string key)
    {
        if (Draft != null) Draft.Error(key);
        else SetStatus(UiText.Get(key));
    }

    internal Task PrepareDraftAsync(params string[] paths) => PrepareFilesAsync(paths, null);

    internal async Task PrepareFilesAsync(string[] paths, StudioTrack? replace)
    {
        if (Draft?.Uploading == true || State is not { } state || paths.Length == 0) return;
        var draft = Draft;
        var generation = navigation.NavigationGeneration;
        var token = navigation.History.Token;
        bool Current() => !token.IsCancellationRequested && IsCurrent(generation, state.Owner.Id)
            && State?.Owner.Id == state.Owner.Id && Draft == draft && (draft == null || editor.IsVisible);
        uploadIcon.IsVisible = false;
        uploading.IsActive = true;
        draft?.SetBusy(true);
        try
        {
            var files = await Task.Run(() =>
            {
                var accepted = new List<StudioAudioFile>();
                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    // Parser failures may include local paths or untrusted tag contents.
                    try { accepted.Add(StudioAudioFile.Read(path)); }
                    catch (Exception) { }
                }
                return accepted;
            }, token);
            if (!Current()) return;
            if (files.Count == 0) { DraftError("studio.invalidAudio"); return; }
            if (draft != null)
            {
                draft.ChangeFiles(files, replace);
            }
            else
            {
                Draft = new StudioDraft(new StudioRelease(files, state.Owner.Username), runtime,
                    ClearDraft, () => ShowDraft(false), () => runtime.Run(UploadAsync), track => runtime.Run(() => PickAsync(track)),
                    new StudioPreview(runtime, playbackState, playback, controls), TrackEditor);
                Draft.UpdateQuota(State!.Owner.EffectiveUploadQuota);
                editor.Content = Draft.View;
                SetStatus(State.Tracks is { Items.Length: 0, NextHref: null } ? UiText.Get("studio.empty") : "");
                ShowDraft(true);
            }
            if (files.Count != paths.Length) DraftError("studio.skipped");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (!runtime.IsDisposed)
            {
                uploading.IsActive = false;
                uploadIcon.IsVisible = true;
                if (draft == Draft) draft?.SetBusy(false);
            }
        }
    }

    private void ShowDraft(bool show)
    {
        if (show) Draft?.Resume();
        else Draft?.Suspend();
        dashboard.IsHitTestVisible = true;
        dashboard.IsVisible = !show;
        editor.IsVisible = show;
        draftLabel.Text = UiText.Get(Draft == null ? "studio.uploadTrack" : "studio.draft");
        draftTransition.Stop();
        dashboard.Opacity = editor.Opacity = 1;
        if (DesktopMotion.PrefersReducedMotion() || !show && Draft == null) return;
        FrameworkElement target = show ? editor : dashboard;
        target.Opacity = 0;
        draftTransition.TickCallback = t => target.Opacity = t;
        draftTransition.CompletedCallback = () => target.Opacity = 1;
        draftTransition.Start();
    }

    internal void DisposeDraft()
    {
        draftTransition.Stop();
        Draft?.Dispose();
        Draft = null;
    }

    private void ClearDraft()
    {
        if (Draft == null) return;
        editor.Content = null;
        Draft.Dispose();
        Draft = null;
        ShowDraft(false);
    }
}
