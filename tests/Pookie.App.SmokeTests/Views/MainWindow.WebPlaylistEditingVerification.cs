using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyWebPlaylistEditingUiAsync()
    {
        var fixture = new WebPlaylistEditingFixture(new CollectionFixtureTransport().Playlist with { Sharing = "private" });
        api.Session = new("fixture", "web-fixture", "Test");
        api.Transport = fixture; me = new() { Id = 42, Username = "Owner" };
        signedIn.Value = true;
        Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
        await ShowWorkspaceAsync();
        await imageDiskCache.WriteAsync(fixture.Playlist.ArtworkUrl!, ArtworkFixtureBitmap(500), lifetime.Token);
        ClearLibraryData(); ResetFollowing(); ResetReposts();
        var item = LibraryData.FromPlaylist(fixture.Playlist);
        await OpenLibraryItemAsync(item);
        await WaitForLikedLayoutAsync(() => compactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window));
        if (!playlistEdits.CanEdit() || !playlistEdits.HasCompleteOrder()) throw new InvalidOperationException("Owned web playlist has no editing actions.");
        var row = compactTrackRows.First(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window);
        var rowMenu = PopupAppearance.MenuFor(row.Root);
        rowMenu.Show(row.Root);
        if (!rowMenu.Buttons.Select(button => button.Command?.Id).Where(id => id?.StartsWith("pookie.playlist.") == true)
            .SequenceEqual(["pookie.playlist.remove", "pookie.playlist.down"]))
            throw new InvalidOperationException("The first owned playlist row should offer removal and moving down.");
        rowMenu.Close(true);
        var menu = PopupAppearance.MenuFor(collectionMore);
        menu.Show(collectionMore);
        if (!menu.Buttons.Any(button => button.Command?.Id == "pookie.collection.edit"))
            throw new InvalidOperationException("The owner's edit action is missing.");
        menu.Close(true);
        playlistEditor.Open();
        await WaitForLikedLayoutAsync(() => playlistEditor.Dialog.IsOpen && !playlistEditor.Dialog.Running);
        if (playlistEditor.SaveButton.IsVisible || playlistEditor.SaveButton.IsEnabled || !playlistEditor.Focus.IsFocused || !playlistEditor.Dialog.HasGlassBackdrop || !playlistEditor.Dialog.UsesCachedTransition)
            throw new InvalidOperationException("Playlist editor lost matte overlay glass, neutral focus or enabled an unchanged save.");
        var cleanHeight = playlistEditor.Frame.Bounds.Height; var cleanTabs = playlistEditor.Tabs.Bounds;
        var reveals = new HashSet<double>();
        void SampleReveal() => reveals.Add(Math.Round(playlistEditor.SaveReveal.Opacity, 2));
        Window.FrameRendered += SampleReveal;
        playlistEditor.Name.Text = fixture.Playlist.Title + "!";
        await WaitForLikedLayoutAsync(() => !playlistEditor.SaveReveal.Animating);
        if (!playlistEditor.SaveButton.IsVisible || !playlistEditor.SaveButton.IsEnabled || playlistEditor.Footer.IsVisible ||
            playlistEditor.SaveButton.ActualWidth != 44 || playlistEditor.SaveButton.ActualHeight != 44 ||
            Math.Abs(playlistEditor.SaveButton.Bounds.Top - playlistEditor.Frame.Bounds.Top - 24) > 1 ||
            Math.Abs(playlistEditor.Frame.Bounds.Right - playlistEditor.SaveButton.Bounds.Right - 24) > 1 ||
            playlistEditor.Tabs.Bounds != cleanTabs || Math.Abs(playlistEditor.Frame.Bounds.Height - cleanHeight) > 1)
            throw new InvalidOperationException("Dirty editing did not reveal the round header save without moving tabs, resizing or restoring footer buttons.");
        playlistEditor.Name.Text = fixture.Playlist.Title;
        await WaitForLikedLayoutAsync(() => !playlistEditor.SaveReveal.Animating);
        Window.FrameRendered -= SampleReveal;
        if (playlistEditor.SaveButton.IsVisible || playlistEditor.SaveButton.IsEnabled || reveals.Count < 6)
            throw new InvalidOperationException("Reverting all changes retained the header save action or skipped the fade's intermediate frames.");
        if (playlistEditor.Cover.Bounds.Right >= playlistEditor.Name.Bounds.Left || playlistEditor.Cover.ActualWidth != 128)
            throw new InvalidOperationException("Artwork is not beside the title/description fields.");
        var coverPoint = new Point(playlistEditor.Cover.Bounds.X + 20, playlistEditor.Cover.Bounds.Y + 20);
        var coverBefore = OperatingSystem.IsLinux() ? ReadPlaylistEditorPixel(coverPoint) : 0;
        MoveActionPointer(SettingsCenter(playlistEditor.Cover));
        await WaitForLikedLayoutAsync(() => playlistEditor.ArtworkOverlay.Opacity >= .99);
        if (OperatingSystem.IsLinux() && ReadPlaylistEditorPixel(coverPoint) == coverBefore)
            throw new InvalidOperationException("Native artwork pixels stayed unchanged despite the hovered overlay state.");
        CaptureUiPreview("web-playlist-editor-cover-hover");
        MoveActionPointer(new(1, 1));
        await WaitForLikedLayoutAsync(() => playlistEditor.ArtworkOverlay.Opacity <= .01);
        await VerifyPlaylistEditorMotionAsync();
        await VerifyPlaylistEditorSizingAsync();
        playlistEditor.SelectTab(2);
        await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        var typeButton = (Button)playlistEditor.ReleaseType.Content!;
        RouteWaveformClick(SettingsCenter(typeButton));
        await WaitForLikedLayoutAsync(() => PopupAppearance.MenuFor(typeButton).Reveal == 1);
        RouteShareKey(Key.Escape);
        if (!playlistEditor.Dialog.IsOpen || PopupAppearance.MenuFor(typeButton).IsOpen)
            throw new InvalidOperationException("Release type did not use the app popup or Escape dismissed the whole editor.");
        await WaitForLikedLayoutAsync(() => !PopupAppearance.MenuFor(typeButton).IsVisible);
        playlistEditor.Date.Text = "30.02.2026";
        if (!playlistEditor.SaveButton.IsVisible || playlistEditor.SaveButton.IsEnabled || !playlistEditor.Validation.IsVisible) throw new InvalidOperationException("Invalid release date has no visible validation or actionable header state.");
        playlistEditor.Date.Text = playlistEditor.OriginalDate;
        Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
        playlistEditor.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
        if (playlistEditor.Footer.IsVisible || playlistEditor.Frame.Bounds.Top < 0 || playlistEditor.Frame.Bounds.Bottom > Window.ClientSize.Height)
            throw new InvalidOperationException("Unchanged playlist editing retained an empty footer or escaped the smaller viewport.");
        CaptureUiPreview("web-playlist-editor-small");
        playlistEditor.Date.Text = "30.02.2026";
        playlistEditor.SelectTab(2);
        await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        var releaseScroll = (ScrollViewer)playlistEditor.Pages.PageContent(2);
        var releaseOverflow = SmoothScroll.Maximum(releaseScroll);
        if (releaseOverflow > 1 || releaseScroll.Bounds.Bottom > playlistEditor.Footer.Bounds.Top ||
            Math.Abs(playlistEditor.SaveButton.Bounds.Top - playlistEditor.Frame.Bounds.Top - 24) > 1)
            throw new InvalidOperationException($"Compact release fields do not fit the small window with validation or covered the footer: overflow={releaseOverflow}, viewport={releaseScroll.Bounds}, footer={playlistEditor.Footer.Bounds}, save={playlistEditor.SaveButton.Bounds}, card={playlistEditor.Frame.Bounds}.");
        await WaitForLoginFrameAsync();
        CaptureUiPreview("web-playlist-editor-release-small");
        playlistEditor.Date.Text = playlistEditor.OriginalDate;
        Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
        await WaitForLoginFrameAsync();
        playlistEditor.SelectTab(0);
        await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        var originalIds = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        playlistEditor.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        playlistEditor.EditDraftTrack(0, 1); playlistEditor.EditDraftTrack(2, 0);
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(originalIds) || !playlistEditor.SaveButton.IsEnabled)
            throw new InvalidOperationException("Draft track changes wrote before Save or did not enable it.");
        await WaitForLikedLayoutAsync(() => playlistEditor.TrackRows.Children.OfType<Grid>().All(row => row.ActualHeight == 56));
        await WaitForLoginFrameAsync();
        CaptureUiPreview("web-playlist-editor-tracks");
        playlistEditor.Close(); await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.IsVisible);
        playlistEditor.Open(); await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.Running);
        if (!playlistEditor.Tracks.Select(track => track.Id).SequenceEqual(originalIds) || playlistEditor.Tab.Value != 0 || playlistEditor.SaveButton.IsEnabled)
            throw new InvalidOperationException("Cancel retained a staged reorder/removal or reopened on an outdated tab.");
        playlistEditor.Name.Text = "Обновлённый плейлист 🎵"; playlistEditor.Description.Text = "Первая строка\nВторая строка";
        playlistEditor.Genre.Text = "Alternative Rock"; playlistEditor.Tags.Text = "rock \"indie rock\""; playlistEditor.Date.Text = "13.11.2026";
        playlistEditor.Permalink.Text = "updated-playlist";
        playlistEditor.Buy.Text = "https://example.com/buy"; playlistEditor.Label.Text = "Pookie Records";
        playlistEditor.License.Select("cc-by");
        playlistEditor.IsPrivate = false; playlistEditor.Refresh();
        await WaitForLikedLayoutAsync(() => !playlistEditor.Privacy.Animating);
        CaptureUiPreview("web-playlist-editor");
        playlistEditor.SelectTab(2); await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        CaptureUiPreview("web-playlist-editor-release");
        playlistEditor.SelectTab(3); await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        CaptureUiPreview("web-playlist-editor-access");
        var accessHeight = playlistEditor.Frame.Bounds.Height;
        var addressTint = playlistEditor.PermalinkGlass.Background;
        playlistEditor.Permalink.Text = "черебара";
        await WaitForLoginFrameAsync();
        var intermediateTint = playlistEditor.PermalinkGlass.Background;
        await Task.Delay(200, lifetime.Token); await WaitForLoginFrameAsync();
        if (playlistEditor.SaveButton.IsEnabled || playlistEditor.Validation.IsVisible || playlistEditor.Footer.IsVisible ||
            playlistEditor.PermalinkGlass.Background == addressTint || intermediateTint == playlistEditor.PermalinkGlass.Background ||
            playlistEditor.Permalink.Foreground != playlistEditor.PermalinkGlass.Label.Foreground ||
            playlistEditor.Permalink.Foreground.R <= playlistEditor.Permalink.Foreground.G ||
            Math.Abs(playlistEditor.Frame.Bounds.Height - accessHeight) > 1)
            throw new InvalidOperationException("Invalid address did not smoothly tint its glass or introduced a validation footer/layout jump.");
        CaptureUiPreview("web-playlist-editor-invalid-address");
        playlistEditor.Permalink.Text = "updated-playlist";
        await WaitForLikedLayoutAsync(() => playlistEditor.PermalinkGlass.Background == addressTint && playlistEditor.SaveButton.IsEnabled);
        playlistEditor.SelectTab(0); await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
        fixture.UpdateHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = playlistEditor.SaveAsync();
        if (playlistEditor.SaveButton.IsEnabled || playlistEditor.CloseButton.IsEnabled) throw new InvalidOperationException("Pending edit remains actionable.");
        playlistEditor.Close();
        if (!playlistEditor.Dialog.IsOpen) throw new InvalidOperationException("Pending edit was dismissed without completing.");
        fixture.UpdateHold.SetResult(); await save;
        if (collectionTitle.Text != "Обновлённый плейлист 🎵" || libraryState.Displayed?.Playlist?.Sharing != "public" || playlistEditor.Dialog.IsOpen ||
            !libraryPages["collections"].Items.Any(entry => entry.Title == "Обновлённый плейлист 🎵") ||
            fixture.Playlist is not { Genre: "Alternative Rock", TagList: "rock \"indie rock\"", ReleaseDate: "2026-11-13T00:00:00.000Z", Permalink: "updated-playlist",
                PurchaseUrl: "https://example.com/buy", LabelName: "Pookie Records", License: "cc-by" })
            throw new InvalidOperationException("Confirmed edit did not update the page and library.");
        await playlistEdits.EditTrackAsync(libraryState.Collection!.Items[0].Track!, 0, 1);
        if (libraryState.Collection.Items[0].Track?.Id != 9001 || fixture.Playlist.Tracks[0].Id != 9001)
            throw new InvalidOperationException("Reordering did not refresh the displayed source order.");
        await playlistEdits.EditTrackAsync(libraryState.Collection.Items[0].Track!, 0, 0);
        if (libraryState.Collection.Items.Any(entry => entry.Track?.Id == 9001) || libraryState.Displayed?.Playlist?.TrackCount != 11)
            throw new InvalidOperationException("Removed track stayed in the playlist view.");
        playlistEditor.Open();
        await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.Running);
        var beforeDraftSave = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        playlistEditor.EditDraftTrack(0, 1); playlistEditor.EditDraftTrack(2, 0);
        var expectedDraft = playlistEditor.Tracks.Select(track => track.Id).ToArray();
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(beforeDraftSave))
            throw new InvalidOperationException("Staged tracks were written eagerly.");
        await WaitForLoginFrameAsync();
        RouteWaveformClick(SettingsCenter(playlistEditor.SaveButton));
        await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.IsOpen && !playlistEdits.IsPending(api.Session!, fixture.Playlist.Id));
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(expectedDraft) || fixture.Playlist.TrackCount != 10)
            throw new InvalidOperationException("Save did not commit the exact staged track order/count.");
        fixture.Playlist = fixture.Playlist with { TrackCount = 15 };
        await playlistEdits.ReloadAsync(item, api.Session!);
        playlistEditor.Open();
        if (playlistEditor.SaveButton.IsEnabled || playlistEditor.OrderComplete || playlistEdits.HasCompleteOrder())
            throw new InvalidOperationException($"Hidden-track editing state: save={playlistEditor.SaveButton.IsEnabled}, complete={playlistEdits.HasCompleteOrder()}, count={libraryState.Displayed?.Playlist?.TrackCount}, tracks={libraryState.Displayed?.Playlist?.Tracks.Length}, open={playlistEditor.Dialog.IsOpen}, canEdit={playlistEdits.CanEdit()}.");
        var retained = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        playlistEditor.Name.Text = "Плейлист со скрытыми треками";
        if (!playlistEditor.SaveButton.IsEnabled) throw new InvalidOperationException("Incomplete track snapshot blocked a metadata-only save.");
        await playlistEditor.SaveAsync();
        if (fixture.Playlist.TrackCount != 15 || !fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(retained) || collectionTitle.Text != "Плейлист со скрытыми треками")
            throw new InvalidOperationException("Metadata editing changed hidden count or visible order.");
        var refusedPartialOrder = false;
        try { await playlistEdits.EditTrackAsync(libraryState.Collection.Items[0].Track!, 0, 0); }
        catch (SoundCloudException) { refusedPartialOrder = true; }
        if (!refusedPartialOrder || fixture.Playlist.TrackCount != 15)
            throw new InvalidOperationException("A partial web snapshot was overwritten during removal.");
        menu.Show(collectionMore);
        await WaitForLikedLayoutAsync(() => menu.Reveal == 1);
        var originalHeight = menu.Card.ActualHeight;
        var delete = menu.Buttons.Single(b => b.Command?.Id == "pookie.collection.delete");
        var menuHeights = new List<double>();
        var sawScrollbar = false;
        void SampleMenu()
        {
            menuHeights.Add(menu.Card.ActualHeight);
            sawScrollbar |= VisualTree.Find(menu.Card, node => node is ScrollBar { IsVisible: true, Opacity: > 0 }) != null;
        }
        Window.FrameRendered += SampleMenu;
        RouteWaveformClick(SettingsCenter(delete));
        await WaitForLikedLayoutAsync(() => menu.Buttons.Count == 2 && double.IsNaN(menu.Card.Height) && menu.Card.ActualHeight < originalHeight);
        if (!DesktopMotion.PrefersReducedMotion() && !menuHeights.Any(h => h < originalHeight - 1 && h > menu.Card.ActualHeight + 1))
            throw new InvalidOperationException("The confirmation skipped intermediate menu sizes.");
        if (playlistEditor.Dialog.IsOpen || !menu.IsOpen || fixture.Deleted)
            throw new InvalidOperationException("Deletion must first request confirmation in the open menu.");
        RouteWaveformClick(SettingsCenter(menu.Buttons[0]));
        await WaitForLikedLayoutAsync(() => menu.Buttons.Contains(delete) && Math.Abs(menu.Card.ActualHeight - originalHeight) < 1);
        Window.FrameRendered -= SampleMenu;
        if (sawScrollbar) throw new InvalidOperationException("A scrollbar appeared during the confirmation round trip.");
        if (!menu.IsOpen || fixture.Deleted) throw new InvalidOperationException("Cancel must restore the playlist menu.");
        RouteWaveformClick(SettingsCenter(delete));
        await WaitForLikedLayoutAsync(() => menu.Buttons.Count == 2 && double.IsNaN(menu.Card.Height) && menu.Card.ActualHeight < originalHeight);
        CaptureUiPreview("web-playlist-delete-confirmation");
        RouteWaveformClick(SettingsCenter(menu.Buttons[1]));
        await WaitForLikedLayoutAsync(() => fixture.Deleted && !playlistEdits.IsPending(api.Session!, fixture.Playlist.Id));
        if (!fixture.Deleted || page.Value != Page.LibraryPlaylists || libraryPages["collections"].Items.Any(entry => entry.Playlist?.Id == fixture.Playlist.Id))
            throw new InvalidOperationException("Deleted playlist remained in the library.");
        Console.WriteLine("WEB_PLAYLIST_EDIT_UI_OK: matte glass overlay, four sliding tabs, neutral focus, changed-only save, metadata/privacy confirmation, cancelable staged track edits, pending isolation, reorder/remove, hidden-track protection and inline deletion confirmation/library refresh; fixture only");
    }

    private async Task VerifyPlaylistEditorMotionAsync(bool presented = false, nint nativeDisplay = 0)
    {
        var body = (GlassCard)VisualTree.Find(playlistEditor.Frame, element => element is GlassCard)!;
        foreach (var tab in new[] { 1, 2, 3, 0, 3, 2, 1, 0 })
        {
            var gaps = new List<double>(); var renders = new List<double>();
            var previous = System.Diagnostics.Stopwatch.GetTimestamp();
            var wasMoving = false;
            var edgeErrors = new List<double>(); var distinctHeights = new HashSet<double>();
            var incoming = (UIElement)playlistEditor.Pages.PageContent(tab).Parent!;
            var caption = VisualTree.Find(playlistEditor.PageContents[tab], element => element is TextBlock { IsVisible: true }) as TextBlock;
            var midFadeFrames = 0;
            var backdrop = playlistEditor.Dialog.BackdropVersion; var allocations = playlistEditor.Dialog.OpticalAllocations;
            var reflections = body.ReflectionRasterizations; var texture = body.OpticalImage;
            var lostGlass = false;
            void Frame()
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                var moving = playlistEditor.Pages.Animating || playlistEditor.Frame.Resizing;
                // Polling for completion can request a frame after an idle wait.
                // Measure continuous motion through its final frame, not that idle gap.
                if (moving || wasMoving)
                {
                    gaps.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                    if (!Window.LastFramePerformanceStats.IsEmpty) renders.Add(Window.LastFramePerformanceStats.FrameMs);
                    distinctHeights.Add(playlistEditor.Frame.Bounds.Height);
                    if (nativeDisplay != 0 && ReadPlaylistEditorEdgeError(nativeDisplay) is { } error) edgeErrors.Add(error);
                    if (nativeDisplay != 0 && incoming.Opacity is > .45 and < .85 && caption is { ActualHeight: > 0 })
                    {
                        if (ReadWindowTextPeak(nativeDisplay, caption.Bounds.Inflate(24, 0)) > 70) midFadeFrames++;
                    }
                }
                previous = now; wasMoving = moving;
                lostGlass |= playlistEditor.Pages.ContentOverlaps || !playlistEditor.Dialog.HasGlassBackdrop ||
                    texture != null && (!ReferenceEquals(texture, body.OpticalImage) || !body.IsOpticsCurrent);
            }
            if (presented) WindowPresentation.FramePresented(Window) += Frame;
            else Window.FrameRendered += Frame;
            try
            {
                playlistEditor.SelectTab(tab);
                await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
                await WaitForLoginFrameAsync();
            }
            finally
            {
                if (presented) WindowPresentation.FramePresented(Window) -= Frame;
                else Window.FrameRendered -= Frame;
            }
            double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt(Math.Min(values.Count - 1, (int)(values.Count * .95)));
            var renderTiming = renders.Count == 0 ? "n/a" : P95(renders).ToString("F1") + "ms";
            Console.WriteLine($"PLAYLIST_EDITOR_PERF live={presented} pixels={nativeDisplay != 0} tab={tab} frames={gaps.Count} heights={distinctHeights.Count} gap_p95={P95(gaps):F1}ms max={gaps.Max():F1}ms render_p95={renderTiming} edge_samples={edgeErrors.Count} edge_p95_px={P95(edgeErrors):F1} edge_max_px={edgeErrors.DefaultIfEmpty().Max():F1} mid_fade_text={midFadeFrames} reflections={body.ReflectionRasterizations - reflections} allocations={playlistEditor.Dialog.OpticalAllocations - allocations} address_reflections={playlistEditor.PermalinkGlass.ReflectionRasterizations}");
            if (nativeDisplay != 0 && caption != null && midFadeFrames == 0)
                throw new InvalidOperationException("Incoming tab text was absent from the native window until the fade completed.");
            if (nativeDisplay != 0 && (edgeErrors.Count < gaps.Count / 2 || P95(edgeErrors) > 2))
                throw new InvalidOperationException("Native card contour did not follow the measured resize geometry.");
            if (nativeDisplay == 0 && (P95(gaps) > 20 || gaps.Max() > 50 || P95(renders) > 16.7) || lostGlass ||
                playlistEditor.Dialog.BackdropVersion != backdrop || playlistEditor.Dialog.OpticalAllocations != allocations || body.ReflectionRasterizations != reflections)
                throw new InvalidOperationException("Playlist tab transition exceeded its frame budget, overlapped pages or rebuilt glass.");
        }
    }

    private async Task VerifyPlaylistEditorSizingAsync()
    {
        var basicHeight = playlistEditor.Frame.Bounds.Height;
        if (basicHeight >= 440 || playlistEditor.TrackSummary.IsVisible || playlistEditor.TrackSummary.Text.Length != 0)
            throw new InvalidOperationException("Basic editing still uses the oversized fixed card or retains redundant track copy.");
        var samples = new HashSet<double>();
        var backdrop = playlistEditor.Dialog.BackdropVersion; var allocations = playlistEditor.Dialog.OpticalAllocations;
        void Frame()
        {
            if (!playlistEditor.Frame.Resizing) return;
            samples.Add(Math.Round(playlistEditor.Frame.Bounds.Height, 1));
            if (playlistEditor.Pages.ContentOverlaps || Math.Abs(playlistEditor.Focus.Bounds.Y - playlistEditor.Frame.Bounds.Y - 24) > .5)
                throw new InvalidOperationException("Resizing duplicated page content or displaced the fixed header inset.");
        }
        Window.FrameRendered += Frame;
        try
        {
            playlistEditor.SelectTab(3);
            await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
            if (playlistEditor.Frame.Bounds.Height >= 320)
                throw new InvalidOperationException("Access did not fit its compact form.");
            playlistEditor.SelectTab(2);
            await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
            if (playlistEditor.Frame.Bounds.Height <= basicHeight + 40)
                throw new InvalidOperationException("Release did not grow to fit the additional settings.");
            playlistEditor.SelectTab(1);
            await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
            while (playlistEditor.Tracks.Count > 1) playlistEditor.EditDraftTrack(playlistEditor.Tracks.Count - 1, 0);
            await WaitForLikedLayoutAsync(() => !playlistEditor.Frame.Resizing);
            if (playlistEditor.Frame.Bounds.Height >= 280 || playlistEditor.TrackSummary.IsVisible || playlistEditor.Footer.IsVisible ||
                Math.Abs(playlistEditor.Pages.Bounds.Bottom - playlistEditor.Frame.Bounds.Bottom) > 1)
                throw new InvalidOperationException("One-track draft retained the tall list viewport, redundant summary or empty footer.");
            CaptureUiPreview("web-playlist-editor-one-track");
            playlistEditor.SelectTab(2); await Task.Delay(45, lifetime.Token);
            playlistEditor.SelectTab(3); await Task.Delay(45, lifetime.Token);
            playlistEditor.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !playlistEditor.Pages.Animating && !playlistEditor.Frame.Resizing);
            if (Math.Abs(playlistEditor.Frame.Bounds.Height - basicHeight) > 1 || samples.Count < 6 ||
                playlistEditor.Dialog.BackdropVersion != backdrop || playlistEditor.Dialog.OpticalAllocations != allocations)
                throw new InvalidOperationException("Interrupted resize skipped its intermediate heights, lost the selected page size or rebuilt glass.");
        }
        finally { Window.FrameRendered -= Frame; }
        playlistEditor.Close(); await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.IsVisible);
        playlistEditor.Open(); await WaitForLikedLayoutAsync(() => !playlistEditor.Dialog.Running);
        Console.WriteLine("PLAYLIST_EDITOR_SIZE_OK: compact basic/access, measured release, animated/reversible height, one-track shrink, no redundant summary and retained glass");
    }

    private sealed class WebPlaylistEditingFixture : ISoundCloudTransport
    {
        internal SoundCloudPlaylist Playlist;
        internal bool Deleted;
        internal TaskCompletionSource? UpdateHold;
        internal WebPlaylistEditingFixture(SoundCloudPlaylist playlist) => Playlist = playlist with { User = new() { Id = 42, Username = "Owner" }, TrackPagesComplete = true };
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default) => Task.FromResult(
            uri.AbsolutePath.StartsWith("/playlists/") ? JsonSerializer.SerializeToDocument(Playlist, SoundCloudJson.Default.SoundCloudPlaylist) :
            JsonSerializer.SerializeToDocument(new { collection = Deleted ? Array.Empty<SoundCloudPlaylist>() : new[] { Playlist } },
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public async Task<JsonDocument> EditPlaylistAsync(PlaylistEditRequest request, CancellationToken cancellationToken = default)
        {
            if (UpdateHold != null) { await UpdateHold.Task.WaitAsync(cancellationToken); UpdateHold = null; }
            if (request.Update is { } update)
            {
                var metadata = update.Metadata;
                Playlist = Playlist with { Title = update.Title, Description = update.Description, Sharing = update.Sharing,
                    Permalink = metadata?.Permalink ?? Playlist.Permalink, Genre = metadata?.Genre ?? Playlist.Genre, TagList = metadata?.TagList ?? Playlist.TagList,
                    ReleaseDate = metadata?.ReleaseDate is { } date ? date.Length == 0 ? null : date + "T00:00:00.000Z" : Playlist.ReleaseDate,
                    PlaylistType = metadata?.PlaylistType ?? Playlist.PlaylistType, PurchaseUrl = metadata?.PurchaseUrl ?? Playlist.PurchaseUrl,
                    LabelName = metadata?.LabelName ?? Playlist.LabelName, License = metadata?.License ?? Playlist.License,
                    Tracks = update.TrackIds?.Select(id => Playlist.Tracks.First(track => track.Id == id)).ToArray() ?? Playlist.Tracks,
                    TrackCount = update.TrackIds?.Length ?? Playlist.TrackCount };
            }
            if (request.Kind == "remove" && Playlist.Tracks.Length != Playlist.TrackCount) throw new SoundCloudException("SoundCloud не подтвердил полный список треков плейлиста.");
            if (request.Kind == "remove") Playlist = Playlist with { Tracks = Playlist.Tracks.Where(track => track.Id != request.TrackId).ToArray(), TrackCount = Playlist.TrackCount - 1 };
            if (request.Kind == "delete") Deleted = true;
            return JsonSerializer.SerializeToDocument(Playlist, SoundCloudJson.Default.SoundCloudPlaylist);
        }
    }
}
