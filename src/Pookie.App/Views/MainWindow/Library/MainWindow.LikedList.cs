using Pookie.Localization;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Storage;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly Dictionary<Grid, LikedTrackRow> likedRows = [];
    private readonly Storage.AsyncResourceCache<string, float[]> waveformRequests = new(256, new Storage.CacheBudget(4 * 1024 * 1024), samples => samples.LongLength * sizeof(float));
    private readonly SemaphoreSlim waveformGate = new(3);
    private double likedPlaybackPosition;
    private readonly HashSet<long> revealedWaveforms = [];

    private ItemsControl CreateLikedList()
    {
        var result = ViewportList().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap));
        result.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = CreateLibraryTrackRow(recycleBuffers: true);
            if (OperatingSystem.IsWindows()) ConfigureScrollingWaveRow(row);
            context.Register("row", row.Root);
            return CreateLikedItemMotion(row.Root, result, context);
        }, (_, track, _, context) =>
        {
            BindLikedItemMotion(context, track.Id);
            BindLibraryTrackRow(likedRows[context.Get<Grid>("row")], track);
        },
            (_, _, _, context) =>
            {
                ClearLikedItemMotion(context);
                ClearLibraryTrackRow(likedRows[context.Get<Grid>("row")]);
            });
        return result;
    }

    private LikedTrackRow CreateLibraryTrackRow(Action<SoundCloudTrack>? select = null, Action<SoundCloudTrack, double>? seek = null, bool recycleBuffers = false)
        => CreateTrackRow(select ?? SelectLibraryTrack, seek ?? ((track, fraction) => Run(() => SeekLikedTrackAsync(track, fraction))),
            TrackRowAppearance.Library, recycleBuffers);

    private void BindLibraryTrackRow(LikedTrackRow row, SoundCloudTrack track)
    {
        row.Bind(track);
        var url = track.ArtworkUrl ?? track.User?.AvatarUrl;
        if (!likedArtworkTracks.TryGetValue(row.Cover, out var binding) || binding != (track.Id, url) || row.Cover.Source is not ImageSource)
        {
            likedArtworkTracks[row.Cover] = (track.Id, url);
            SetCardArtwork(row.Cover, libraryCoverCache.GetValueOrDefault(track.Id), url);
            Run(() => LoadLikedArtworkAsync(row.Cover, track));
        }
        Run(() => LoadLikedWaveformAsync(row, track));
        Run(() => LoadLikedTrackArtAsync(row, track));
        RefreshLikedRow(row);
    }

    private void ClearLibraryTrackRow(LikedTrackRow row)
    {
        likedArtworkTracks.Remove(row.Cover);
        ClearCardArtwork(row.Cover);
        row.Reset();
    }

    private void RefreshLikedRow(LikedTrackRow row)
    {
        if (row.Track is not { } track) return;
        row.RefreshRepost(repostedIds.Contains(track.Id), CanRepostTrack(track), IsRepostPending(track));
        var selected = LibraryRowSelected(row);
        row.Refresh(selected, isPlaying.Value, IsTrackLiked(track), CanLikeTrack(track),
            selected ? likedPlaybackPosition : 0, IsLikePending(track));
    }
    private void RefreshLikedRows(double? seconds = null)
    {
        if (seconds is { } value) likedPlaybackPosition = value;
        foreach (var row in likedRows.Values) RefreshLikedRow(row);
        RefreshChatMusicRows();
        RefreshSearchPlayback();
        RefreshTrackDetailPlayback(); RefreshCollectionPlayback();
    }

    private bool LibraryRowSelected(LikedTrackRow row) => IsCurrentTrack(row.Track);

    private void RefreshPlaybackPosition(double seconds)
    {
        likedPlaybackPosition = seconds;
        // A waveform tick would invalidate the entire cached page under the
        // modal. Keep the clock live and catch up as the last dialog closes.
        if (current == null || contentSurface.CacheMode is BitmapCache && TrackDialogVisible) return;
        foreach (var row in likedRows.Values)
            if (row.Track?.Id == current.Id) row.RefreshPosition(LibraryRowSelected(row), seconds);
        foreach (var (_, view) in chatMusicViews)
            if (view.IsCurrent() && view.Row.Track?.Id == current.Id && view.Item is { } item &&
                (item.Playlist != null ? playbackQueue.Context?.Key == item.Key : item.Track?.Id == current.Id))
                view.Row.RefreshPosition(true, seconds);
        RefreshTrackDetailPosition();
    }

    private async Task SeekLikedTrackAsync(SoundCloudTrack track, double fraction)
    {
        if (!IsCurrentTrack(track))
        {
            SetQueue(track);
            await PlayAsync(track);
        }
        if (current?.Id != track.Id || !audioReady || disposed) return;
        progress.Value = Math.Clamp(fraction, 0, 1) * progress.Maximum;
        FlushSeek();
    }

    private void CopyTrackLink(SoundCloudTrack track)
    {
        if (TrackLink(track.PermalinkUrl) is { } url) { CopyText(url.AbsoluteUri); return; }
        Run(async () =>
        {
            if (track.Id <= 0) { status.Value = UiText.Get("share.track.missingUrl"); return; }
            var resolved = await api.GetTrackAsync(track.Id, lifetime.Token);
            if (TrackLink(resolved.PermalinkUrl) is { } link) CopyText(link.AbsoluteUri);
            else status.Value = UiText.Get("share.track.linkFailed");
        });
    }

    private static Uri? TrackLink(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var url) &&
        url.Scheme is "https" or "http" && url.Host is "soundcloud.com" or "www.soundcloud.com" && url.UserInfo == ""
            ? new UriBuilder(url) { Scheme = "https", Port = -1 }.Uri : null;

    private void CopyText(string text)
    {
        var clipboard = (Aprillz.MewUI.Platform.IClipboardService?)windowClipboard ?? nativeClipboard ?? Application.Current.PlatformServices.Clipboard;
        status.Value = clipboard?.TrySetText(text) == true ? UiText.Get("clipboard.copiedStatus") : UiText.Get("clipboard.copyFailed");
    }

    private async Task LoadLikedWaveformAsync(LikedTrackRow row, SoundCloudTrack track)
    {
        var samples = await GetTrackWaveformAsync(track);
        if (samples != null && !disposed && ReferenceEquals(row.Track, track))
            row.Waveform.SetSamples(samples, () => revealedWaveforms.Add(track.Id));
    }

    private async Task<float[]?> GetTrackWaveformAsync(SoundCloudTrack track)
    {
        if (!Uri.TryCreate(track.WaveformUrl, UriKind.Absolute, out var uri) || !SoundCloudWebClient.IsMediaUri(uri)) return null;
        if (uri.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            uri = new UriBuilder(uri) { Path = uri.AbsolutePath[..^4] + ".json" }.Uri;
        if (!uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return null;
        return await waveformRequests.GetAsync(uri.AbsoluteUri, () => FetchWaveformAsync(uri), lifetime.Token);
    }

    private Task<float[]?> FetchWaveformAsync(Uri uri) => Task.Run(() => FetchWaveformCoreAsync(uri), lifetime.Token);

    private async Task<float[]?> FetchWaveformCoreAsync(Uri uri)
    {
        await waveformGate.WaitAsync(lifetime.Token);
        try
        {
            var bytes = await new Pookie.App.Playback.WaveformGainResolver(http, dataPaths).ReadAsync(uri, lifetime.Token);
            if (bytes == null) return null;
            using var json = JsonDocument.Parse(bytes);
            var samples = WaveformData.Parse(json.RootElement);
            return samples;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or InvalidOperationException) { return null; }
        finally { waveformGate.Release(); }
    }
}
