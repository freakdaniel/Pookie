namespace Pookie.App;

internal sealed partial class CanvasPresentation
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

    internal void ReleaseCanvas()
    {
        UnsubscribeCanvasNetwork();
        ClearTrackCanvas();
    }
}
