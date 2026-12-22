namespace Pookie.App;

internal sealed partial class CanvasPresentation : IDisposable
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        Func<TrackDetailController> GetTrackDetails);

    private readonly Dependencies Ui;

    internal CanvasPresentation(Dependencies dependencies) => Ui = dependencies;

    /// <inheritdoc/>
    public void Dispose()
    {
        UnsubscribeCanvasNetwork();
        ClearTrackCanvas();
        if (PlayerCanvas != null || CanvasPlayback != null) StopCanvas(reset: true);
    }
}
