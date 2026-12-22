using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal delegate void InvalidatePlaylist(long playlistId, bool details = true);

/// <summary>Session and visual services shared by library dialogs. Account and window are resolved on demand.</summary>
internal sealed record LibraryDialogContext(SoundCloudWebClient Api, Func<SoundCloudUser?> User, bool Demo,
    Func<bool> Disposed, Func<Window> Window, Action<Func<Task>> Run,
    ObservableValue<string> Status, Func<Exception, string> FriendlyError, ArtworkLoader Images,
    ArtworkPresenter Covers, InvalidatePlaylist InvalidatePlaylist, CancellationToken Lifetime);
