using System.Text.Json;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackRows
{
    internal readonly Storage.AsyncResourceCache<string, float[]> WaveformRequests = new(256, new Storage.CacheBudget(4 * 1024 * 1024), samples => samples.LongLength * sizeof(float));
    private readonly SemaphoreSlim waveformGate = new(3);

    internal ItemsControl CreateLikedList()
    {
        var result = ShellAppearance.ViewportList().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap));
        result.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = CreateLibraryTrackRow(recycleBuffers: true);
            if (OperatingSystem.IsWindows()) Ui.ConfigureScrollingWaveRow(row);
            context.Register("row", row.Root);
            return Ui.Likes.CreateLikedItemMotion(row.Root, result, context);
        }, (_, track, _, context) =>
        {
            Ui.Likes.BindLikedItemMotion(context, track.Id);
            BindLibraryTrackRow(Ui.RowState.LikedRows[context.Get<Grid>("row")], track);
        },
            (_, _, _, context) =>
            {
                LibraryCards.ClearLikedItemMotion(context);
                ClearLibraryTrackRow(Ui.RowState.LikedRows[context.Get<Grid>("row")]);
            });
        return result;
    }

    internal LikedTrackRow CreateLibraryTrackRow(Action<SoundCloudTrack>? select = null, Action<SoundCloudTrack, double>? seek = null, bool recycleBuffers = false)
        => CreateTrackRow(select ?? Ui.Likes.SelectLibraryTrack, seek ?? ((track, fraction) => Ui.Runtime.Run(() => SeekLikedTrackAsync(track, fraction))),
            TrackRowAppearance.Library, recycleBuffers);

    internal void BindLibraryTrackRow(LikedTrackRow row, SoundCloudTrack track)
    {
        row.Bind(track);
        row.PlayButton.IsEnabled = Ui.Queue.State.CanPlay(track);
        var url = track.ArtworkUrl ?? track.User?.AvatarUrl;
        if (!Ui.Likes.LikedArtworkTracks.TryGetValue(row.Cover, out var binding) || binding != (track.Id, url) || row.Cover.Source is not ImageSource)
        {
            Ui.Likes.LikedArtworkTracks[row.Cover] = (track.Id, url);
            Ui.Artwork.Covers.SetCardArtwork(row.Cover, Ui.Artwork.Loader.LibraryCoverCache.GetValueOrDefault(track.Id), url);
            Ui.Runtime.Run(() => Ui.Likes.LoadLikedArtworkAsync(row.Cover, track));
        }
        Ui.Runtime.Run(() => LoadLikedWaveformAsync(row, track));
        Ui.Runtime.Run(() => Ui.Artwork.LoadLikedTrackArtAsync(row, track));
        RefreshLikedRow(row);
    }

    internal void ClearLibraryTrackRow(LikedTrackRow row)
    {
        Ui.Likes.LikedArtworkTracks.Remove(row.Cover);
        Ui.Artwork.Covers.ClearCardArtwork(row.Cover);
        row.Reset();
    }

    internal void RefreshLikedRow(LikedTrackRow row)
    {
        if (row.Track is not { } track) return;
        row.RefreshRepost(Ui.Social.RepostedIds.Contains(track.Id), Ui.Social.CanRepostTrack(track), Ui.Social.IsRepostPending(track));
        var selected = LibraryRowSelected(row);
        row.Refresh(selected, Ui.PlaybackState.IsPlaying.Value, Ui.Social.IsTrackLiked(track), Ui.Social.CanLikeTrack(track),
            selected ? Ui.RowState.LikedPlaybackPosition : 0, Ui.Social.IsLikePending(track));
    }

    internal void RefreshLikedRows(double? seconds = null)
    {
        if (seconds is { } value) Ui.RowState.LikedPlaybackPosition = value;
        foreach (var row in Ui.RowState.LikedRows.Values) RefreshLikedRow(row);
        Ui.RefreshChatRows();
        Ui.RefreshSearchPlayback();
        Ui.RefreshTrackPlayback(); Ui.RefreshCollectionPlayback();
    }

    private bool LibraryRowSelected(LikedTrackRow row) => Ui.Likes.IsCurrentTrack(row.Track);

    internal void RefreshPlaybackPosition(double seconds)
    {
        Ui.RowState.LikedPlaybackPosition = seconds;
        // A waveform tick would invalidate the entire cached page under the
        // modal. Keep the clock live and catch up as the last dialog closes.
        if (Ui.PlaybackState.CurrentTrack == null || Ui.ShellControls.ContentSurface.CacheMode is BitmapCache && Ui.DialogsView.TrackDialogVisible) return;
        foreach (var row in Ui.RowState.LikedRows.Values)
            if (row.Track?.Id == Ui.PlaybackState.CurrentTrack.Id) row.RefreshPosition(LibraryRowSelected(row), seconds);
        Ui.RefreshChatPosition(Ui.PlaybackState.CurrentTrack.Id, seconds);
        Ui.RefreshTrackPosition();
    }

    internal async Task SeekLikedTrackAsync(SoundCloudTrack track, double fraction)
    {
        if (!Ui.Likes.IsCurrentTrack(track))
        {
            Ui.Queue.SetQueue(track);
            await Ui.Playback.PlayAsync(track);
        }
        if (Ui.PlaybackState.CurrentTrack?.Id != track.Id || !Ui.PlaybackState.AudioReady || Ui.Runtime.IsDisposed) return;
        Ui.PlayerControls.Progress.Value = Math.Clamp(fraction, 0, 1) * Ui.PlayerControls.Progress.Maximum;
        Ui.Playback.FlushSeek();
    }

    private void CopyTrackLink(SoundCloudTrack track)
    {
        if (ShareContent.TrackLink(track.PermalinkUrl) is { } url) { CopyText(url.AbsoluteUri); return; }
        Ui.Runtime.Run(async () =>
        {
            if (track.Id <= 0) { Ui.Navigation.Status.Value = UiText.Get("share.track.missingUrl"); return; }
            var resolved = await Ui.Runtime.Api.GetTrackAsync(track.Id, Ui.Runtime.Lifetime.Token);
            if (ShareContent.TrackLink(resolved.PermalinkUrl) is { } link) CopyText(link.AbsoluteUri);
            else Ui.Navigation.Status.Value = UiText.Get("share.track.linkFailed");
        });
    }

    internal void CopyText(string text)
    {
        var clipboard = (Aprillz.MewUI.Platform.IClipboardService?)Ui.ShellControls.WindowClipboard ?? Ui.ShellControls.NativeClipboard ?? Application.Current.PlatformServices.Clipboard;
        Ui.Navigation.Status.Value = clipboard?.TrySetText(text) == true ? UiText.Get("clipboard.copiedStatus") : UiText.Get("clipboard.copyFailed");
    }

    internal async Task LoadLikedWaveformAsync(LikedTrackRow row, SoundCloudTrack track)
    {
        var samples = await GetTrackWaveformAsync(track);
        if (samples != null && !Ui.Runtime.IsDisposed && ReferenceEquals(row.Track, track))
            row.Waveform.SetSamples(samples, () => Ui.RowState.RevealedWaveforms.Add(track.Id));
    }

    internal async Task<float[]?> GetTrackWaveformAsync(SoundCloudTrack track)
    {
        if (!Uri.TryCreate(track.WaveformUrl, UriKind.Absolute, out var uri) || !SoundCloudWebClient.IsMediaUri(uri)) return null;
        if (uri.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            uri = new UriBuilder(uri) { Path = uri.AbsolutePath[..^4] + ".json" }.Uri;
        if (!uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return null;
        return await WaveformRequests.GetAsync(uri.AbsoluteUri, () => FetchWaveformAsync(uri), Ui.Runtime.Lifetime.Token);
    }

    private Task<float[]?> FetchWaveformAsync(Uri uri) => Task.Run(() => FetchWaveformCoreAsync(uri), Ui.Runtime.Lifetime.Token);

    private async Task<float[]?> FetchWaveformCoreAsync(Uri uri)
    {
        await waveformGate.WaitAsync(Ui.Runtime.Lifetime.Token);
        try
        {
            var bytes = await new Pookie.App.Playback.WaveformGainResolver(Ui.Runtime.Http, Ui.Runtime.DataPaths).ReadAsync(uri, Ui.Runtime.Lifetime.Token);
            if (bytes == null) return null;
            using var json = JsonDocument.Parse(bytes);
            var samples = WaveformData.Parse(json.RootElement);
            return samples;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or InvalidOperationException) { return null; }
        finally { waveformGate.Release(); }
    }
}
