using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Platform;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class StudioDraft
{
    internal Button Submit { get; }
    internal bool Uploaded { get; private set; }
    internal bool Uploading => sending != null || Uploaded;
    private CancellationTokenSource? sending;
    private bool needsReview;
    internal StudioTransferView Transfer { get; }
    internal Button CancelUpload => Transfer.Cancel;
    private StudioUpload? attempt;

    private async Task<string?> EncodeCoverAsync(CancellationToken token)
    {
        if (staged is not { } source) return null;
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var pixels = new byte[checked(width * height * 4)];
        source.CopyPixels(pixels, width * 4);
        return await Task.Run(() => Convert.ToBase64String(ImageClipboard.EncodePng(pixels, width, height)), token);
    }

    internal async Task<bool> SendAsync(IStudioUploadTransport browser, long owner)
    {
        if (disposed || choosing || Uploading || !Submit.IsEnabled || needsReview) return false;
        Scroll.SetScrollOffsets(0, 0);
        if (Release.HasRelease && string.IsNullOrWhiteSpace(Release.Title) ||
            Release.Tracks.Any(track => string.IsNullOrWhiteSpace(track.Title)))
        {
            Error("studio.titleRequired");
            return false;
        }
        Suspend();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(runtime.Lifetime.Token);
        var token = source.Token;
        sending = source;
        var upload = attempt = browser.CreateUpload(owner);
        try
        {
            Submit.IsEnabled = error.IsVisible = form.IsVisible = false;
            Transfer.Show(Release, staged, heading.Text);
            var profile = await runtime.Api.GetMeAsync(token);
            token.ThrowIfCancellationRequested();
            if (profile.Id != owner) throw new InvalidDataException();
            UpdateQuota(profile.EffectiveUploadQuota);
            if (Release.Warning(quota) is "studio.exceedsQuota" or "studio.batchQuota" or "studio.tooLong") return false;
            var cover = await EncodeCoverAsync(token);
            token.ThrowIfCancellationRequested();
            var updates = new Progress<StudioUploadProgress>(value =>
            {
                if (disposed || attempt != upload) return;
                Transfer.Report(value);
            });
            await upload.SendAsync(Release, license.Value, cover, updates, token);
            Uploaded = true;
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !upload.Saving) { return false; }
        catch (Exception)
        {
            // A lost action response can mean a successful creation. Never resubmit the batch blindly.
            if (disposed) return false;
            needsReview = upload.Saving;
            error.Text = needsReview ? UiText.Format("studio.uploadReview", upload.Created, Release.Tracks.Count)
                : T("studio.uploadFailed");
            error.IsVisible = true;
            return false;
        }
        finally
        {
            sending = null;
            attempt = null;
            if (!disposed && !Uploaded)
            {
                Transfer.Hide();
                form.IsVisible = true;
                Scroll.SetScrollOffsets(0, 0);
                Submit.IsEnabled = !needsReview;
                Resume();
            }
        }
    }
}
