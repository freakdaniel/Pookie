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
        _runtime.Api.Session = new("fixture", "web-fixture", "Test");
        _runtime.Api.Transport = fixture; _identity.User = new() { Id = 42, Username = "Owner" };
        _identity.SignedIn.Value = true;
        Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
        await _account.ShowWorkspaceAsync();
        await _runtime.ImageDiskCache.WriteAsync(fixture.Playlist.ArtworkUrl!, ArtworkFixtureBitmap(500), _runtime.Lifetime.Token);
        _library.ClearLibraryData(); _social.ResetFollowing(); _social.ResetReposts();
        var item = LibraryData.FromPlaylist(fixture.Playlist);
        await _library.OpenLibraryItemAsync(item);
        await WaitForLikedLayoutAsync(() => _rowState.CompactTrackRows.Any(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window));
        if (!_dialogsView.Edits.CanEdit() || !_dialogsView.Edits.HasCompleteOrder()) throw new InvalidOperationException("Owned web playlist has no editing actions.");
        var row = _rowState.CompactTrackRows.First(row => row.CollectionRow && row.Track?.Id == 9000 && row.Root.FindVisualRoot() == Window);
        var rowMenu = PopupAppearance.MenuFor(row.Root);
        rowMenu.Show(row.Root);
        if (!rowMenu.Buttons.Select(button => button.Command?.Id).Where(id => id?.StartsWith("pookie.playlist.") == true)
            .SequenceEqual(["pookie.playlist.remove", "pookie.playlist.down"]))
            throw new InvalidOperationException("The first owned playlist row should offer removal and moving down.");
        rowMenu.Close(true);
        var menu = PopupAppearance.MenuFor(_collection.CollectionMore);
        menu.Show(_collection.CollectionMore);
        if (!menu.Buttons.Any(button => button.Command?.Id == "pookie.collection.edit"))
            throw new InvalidOperationException("The owner's edit action is missing.");
        menu.Close(true);
        _dialogsView.Editor.Open();
        await WaitForLikedLayoutAsync(() => _dialogsView.Editor.Dialog.IsOpen && !_dialogsView.Editor.Dialog.Running);
        if (_dialogsView.Editor.SaveButton.IsVisible || _dialogsView.Editor.SaveButton.IsEnabled || !_dialogsView.Editor.Focus.IsFocused || !_dialogsView.Editor.Dialog.HasGlassBackdrop || !_dialogsView.Editor.Dialog.UsesCachedTransition)
            throw new InvalidOperationException("Playlist editor lost matte overlay glass, neutral focus or enabled an unchanged save.");
        var cleanHeight = _dialogsView.Editor.Frame.Bounds.Height; var cleanTabs = _dialogsView.Editor.Tabs.Bounds;
        var reveals = new HashSet<double>();
        void SampleReveal() => reveals.Add(Math.Round(_dialogsView.Editor.SaveReveal.Opacity, 2));
        Window.FrameRendered += SampleReveal;
        _dialogsView.Editor.Name.Text = fixture.Playlist.Title + "!";
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.SaveReveal.Animating);
        if (!_dialogsView.Editor.SaveButton.IsVisible || !_dialogsView.Editor.SaveButton.IsEnabled || _dialogsView.Editor.Footer.IsVisible ||
            _dialogsView.Editor.SaveButton.ActualWidth != 44 || _dialogsView.Editor.SaveButton.ActualHeight != 44 ||
            Math.Abs(_dialogsView.Editor.SaveButton.Bounds.Top - _dialogsView.Editor.Frame.Bounds.Top - 24) > 1 ||
            Math.Abs(_dialogsView.Editor.Frame.Bounds.Right - _dialogsView.Editor.SaveButton.Bounds.Right - 24) > 1 ||
            _dialogsView.Editor.Tabs.Bounds != cleanTabs || Math.Abs(_dialogsView.Editor.Frame.Bounds.Height - cleanHeight) > 1)
            throw new InvalidOperationException("Dirty editing did not reveal the round header save without moving tabs, resizing or restoring footer buttons.");
        _dialogsView.Editor.Name.Text = fixture.Playlist.Title;
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.SaveReveal.Animating);
        Window.FrameRendered -= SampleReveal;
        if (_dialogsView.Editor.SaveButton.IsVisible || _dialogsView.Editor.SaveButton.IsEnabled || reveals.Count < 6)
            throw new InvalidOperationException("Reverting all changes retained the header save action or skipped the fade's intermediate frames.");
        if (_dialogsView.Editor.Cover.Bounds.Right >= _dialogsView.Editor.Name.Bounds.Left || _dialogsView.Editor.Cover.ActualWidth != 128)
            throw new InvalidOperationException("Artwork is not beside the title/description fields.");
        var coverPoint = new Point(_dialogsView.Editor.Cover.Bounds.X + 20, _dialogsView.Editor.Cover.Bounds.Y + 20);
        var coverBefore = OperatingSystem.IsLinux() ? ReadPlaylistEditorPixel(coverPoint) : 0;
        MoveActionPointer(SettingsCenter(_dialogsView.Editor.Cover));
        await WaitForLikedLayoutAsync(() => _dialogsView.Editor.ArtworkOverlay.Opacity >= .99);
        if (OperatingSystem.IsLinux() && ReadPlaylistEditorPixel(coverPoint) == coverBefore)
            throw new InvalidOperationException("Native artwork pixels stayed unchanged despite the hovered overlay state.");
        CaptureUiPreview("web-playlist-editor-cover-hover");
        MoveActionPointer(new(1, 1));
        await WaitForLikedLayoutAsync(() => _dialogsView.Editor.ArtworkOverlay.Opacity <= .01);
        await VerifyPlaylistEditorMotionAsync();
        await VerifyPlaylistEditorSizingAsync();
        _dialogsView.Editor.SelectTab(2);
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        var typeButton = (Button)_dialogsView.Editor.ReleaseType.Content!;
        RouteWaveformClick(SettingsCenter(typeButton));
        await WaitForLikedLayoutAsync(() => PopupAppearance.MenuFor(typeButton).Reveal == 1);
        RouteShareKey(Key.Escape);
        if (!_dialogsView.Editor.Dialog.IsOpen || PopupAppearance.MenuFor(typeButton).IsOpen)
            throw new InvalidOperationException("Release type did not use the app popup or Escape dismissed the whole editor.");
        await WaitForLikedLayoutAsync(() => !PopupAppearance.MenuFor(typeButton).IsVisible);
        _dialogsView.Editor.Date.Text = "30.02.2026";
        if (!_dialogsView.Editor.SaveButton.IsVisible || _dialogsView.Editor.SaveButton.IsEnabled || !_dialogsView.Editor.Validation.IsVisible) throw new InvalidOperationException("Invalid release date has no visible validation or actionable header state.");
        _dialogsView.Editor.Date.Text = _dialogsView.Editor.OriginalDate;
        Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
        _dialogsView.Editor.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        await WaitForLoginFrameAsync(); await WaitForLoginFrameAsync();
        if (_dialogsView.Editor.Footer.IsVisible || _dialogsView.Editor.Frame.Bounds.Top < 0 || _dialogsView.Editor.Frame.Bounds.Bottom > Window.ClientSize.Height)
            throw new InvalidOperationException("Unchanged playlist editing retained an empty footer or escaped the smaller viewport.");
        CaptureUiPreview("web-playlist-editor-small");
        _dialogsView.Editor.Date.Text = "30.02.2026";
        _dialogsView.Editor.SelectTab(2);
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        var releaseScroll = (ScrollViewer)_dialogsView.Editor.Pages.PageContent(2);
        var releaseOverflow = SmoothScroll.Maximum(releaseScroll);
        if (releaseOverflow > 1 || releaseScroll.Bounds.Bottom > _dialogsView.Editor.Footer.Bounds.Top ||
            Math.Abs(_dialogsView.Editor.SaveButton.Bounds.Top - _dialogsView.Editor.Frame.Bounds.Top - 24) > 1)
            throw new InvalidOperationException($"Compact release fields do not fit the small window with validation or covered the footer: overflow={releaseOverflow}, viewport={releaseScroll.Bounds}, footer={_dialogsView.Editor.Footer.Bounds}, save={_dialogsView.Editor.SaveButton.Bounds}, card={_dialogsView.Editor.Frame.Bounds}.");
        await WaitForLoginFrameAsync();
        CaptureUiPreview("web-playlist-editor-release-small");
        _dialogsView.Editor.Date.Text = _dialogsView.Editor.OriginalDate;
        Window.WindowSize = WindowSize.Resizable(1160, 900, minWidth: 1000, minHeight: 680);
        await WaitForLoginFrameAsync();
        _dialogsView.Editor.SelectTab(0);
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        var originalIds = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        _dialogsView.Editor.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        _dialogsView.Editor.EditDraftTrack(0, 1); _dialogsView.Editor.EditDraftTrack(2, 0);
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(originalIds) || !_dialogsView.Editor.SaveButton.IsEnabled)
            throw new InvalidOperationException("Draft track changes wrote before Save or did not enable it.");
        await WaitForLikedLayoutAsync(() => _dialogsView.Editor.TrackRows.Children.OfType<Grid>().All(row => row.ActualHeight == 56));
        await WaitForLoginFrameAsync();
        CaptureUiPreview("web-playlist-editor-tracks");
        _dialogsView.Editor.Close(); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.IsVisible);
        _dialogsView.Editor.Open(); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.Running);
        if (!_dialogsView.Editor.Tracks.Select(track => track.Id).SequenceEqual(originalIds) || _dialogsView.Editor.Tab.Value != 0 || _dialogsView.Editor.SaveButton.IsEnabled)
            throw new InvalidOperationException("Cancel retained a staged reorder/removal or reopened on an outdated tab.");
        _dialogsView.Editor.Name.Text = "Обновлённый плейлист 🎵"; _dialogsView.Editor.Description.Text = "Первая строка\nВторая строка";
        _dialogsView.Editor.Genre.Text = "Alternative Rock"; _dialogsView.Editor.Tags.Text = "rock \"indie rock\""; _dialogsView.Editor.Date.Text = "13.11.2026";
        _dialogsView.Editor.Permalink.Text = "updated-playlist";
        _dialogsView.Editor.Buy.Text = "https://example.com/buy"; _dialogsView.Editor.Label.Text = "Pookie Records";
        _dialogsView.Editor.License.Select("cc-by");
        _dialogsView.Editor.IsPrivate = false; _dialogsView.Editor.Refresh();
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Privacy.Animating);
        CaptureUiPreview("web-playlist-editor");
        _dialogsView.Editor.SelectTab(2); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        CaptureUiPreview("web-playlist-editor-release");
        _dialogsView.Editor.SelectTab(3); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        CaptureUiPreview("web-playlist-editor-access");
        var accessHeight = _dialogsView.Editor.Frame.Bounds.Height;
        var addressTint = _dialogsView.Editor.PermalinkGlass.Background;
        _dialogsView.Editor.Permalink.Text = "черебара";
        await WaitForLoginFrameAsync();
        var intermediateTint = _dialogsView.Editor.PermalinkGlass.Background;
        await Task.Delay(200, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
        if (_dialogsView.Editor.SaveButton.IsEnabled || _dialogsView.Editor.Validation.IsVisible || _dialogsView.Editor.Footer.IsVisible ||
            _dialogsView.Editor.PermalinkGlass.Background == addressTint || intermediateTint == _dialogsView.Editor.PermalinkGlass.Background ||
            _dialogsView.Editor.Permalink.Foreground != _dialogsView.Editor.PermalinkGlass.Label.Foreground ||
            _dialogsView.Editor.Permalink.Foreground.R <= _dialogsView.Editor.Permalink.Foreground.G ||
            Math.Abs(_dialogsView.Editor.Frame.Bounds.Height - accessHeight) > 1)
            throw new InvalidOperationException("Invalid address did not smoothly tint its glass or introduced a validation footer/layout jump.");
        CaptureUiPreview("web-playlist-editor-invalid-address");
        _dialogsView.Editor.Permalink.Text = "updated-playlist";
        await WaitForLikedLayoutAsync(() => _dialogsView.Editor.PermalinkGlass.Background == addressTint && _dialogsView.Editor.SaveButton.IsEnabled);
        _dialogsView.Editor.SelectTab(0); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
        fixture.UpdateHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = _dialogsView.Editor.SaveAsync();
        if (_dialogsView.Editor.SaveButton.IsEnabled || _dialogsView.Editor.CloseButton.IsEnabled) throw new InvalidOperationException("Pending edit remains actionable.");
        _dialogsView.Editor.Close();
        if (!_dialogsView.Editor.Dialog.IsOpen) throw new InvalidOperationException("Pending edit was dismissed without completing.");
        fixture.UpdateHold.SetResult(); await save;
        if (_collection.CollectionTitle.Text != "Обновлённый плейлист 🎵" || _libraryView.State.Displayed?.Playlist?.Sharing != "public" || _dialogsView.Editor.Dialog.IsOpen ||
            !_library.LibraryPages["collections"].Items.Any(entry => entry.Title == "Обновлённый плейлист 🎵") ||
            fixture.Playlist is not { Genre: "Alternative Rock", TagList: "rock \"indie rock\"", ReleaseDate: "2026-11-13T00:00:00.000Z", Permalink: "updated-playlist",
                PurchaseUrl: "https://example.com/buy", LabelName: "Pookie Records", License: "cc-by" })
            throw new InvalidOperationException("Confirmed edit did not update the page and library.");
        await _dialogsView.Edits.EditTrackAsync(_libraryView.State.Collection!.Items[0].Track!, 0, 1);
        if (_libraryView.State.Collection.Items[0].Track?.Id != 9001 || fixture.Playlist.Tracks[0].Id != 9001)
            throw new InvalidOperationException("Reordering did not refresh the displayed source order.");
        await _dialogsView.Edits.EditTrackAsync(_libraryView.State.Collection.Items[0].Track!, 0, 0);
        if (_libraryView.State.Collection.Items.Any(entry => entry.Track?.Id == 9001) || _libraryView.State.Displayed?.Playlist?.TrackCount != 11)
            throw new InvalidOperationException("Removed track stayed in the playlist view.");
        _dialogsView.Editor.Open();
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.Running);
        var beforeDraftSave = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        _dialogsView.Editor.EditDraftTrack(0, 1); _dialogsView.Editor.EditDraftTrack(2, 0);
        var expectedDraft = _dialogsView.Editor.Tracks.Select(track => track.Id).ToArray();
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(beforeDraftSave))
            throw new InvalidOperationException("Staged tracks were written eagerly.");
        await WaitForLoginFrameAsync();
        RouteWaveformClick(SettingsCenter(_dialogsView.Editor.SaveButton));
        await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.IsOpen && !_dialogsView.Edits.IsPending(_runtime.Api.Session!, fixture.Playlist.Id));
        if (!fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(expectedDraft) || fixture.Playlist.TrackCount != 10)
            throw new InvalidOperationException("Save did not commit the exact staged track order/count.");
        fixture.Playlist = fixture.Playlist with { TrackCount = 15 };
        await _dialogsView.Edits.ReloadAsync(item, _runtime.Api.Session!);
        _dialogsView.Editor.Open();
        if (_dialogsView.Editor.SaveButton.IsEnabled || _dialogsView.Editor.OrderComplete || _dialogsView.Edits.HasCompleteOrder())
            throw new InvalidOperationException($"Hidden-track editing state: save={_dialogsView.Editor.SaveButton.IsEnabled}, complete={_dialogsView.Edits.HasCompleteOrder()}, count={_libraryView.State.Displayed?.Playlist?.TrackCount}, tracks={_libraryView.State.Displayed?.Playlist?.Tracks.Length}, open={_dialogsView.Editor.Dialog.IsOpen}, canEdit={_dialogsView.Edits.CanEdit()}.");
        var retained = fixture.Playlist.Tracks.Select(track => track.Id).ToArray();
        _dialogsView.Editor.Name.Text = "Плейлист со скрытыми треками";
        if (!_dialogsView.Editor.SaveButton.IsEnabled) throw new InvalidOperationException("Incomplete track snapshot blocked a metadata-only save.");
        await _dialogsView.Editor.SaveAsync();
        if (fixture.Playlist.TrackCount != 15 || !fixture.Playlist.Tracks.Select(track => track.Id).SequenceEqual(retained) || _collection.CollectionTitle.Text != "Плейлист со скрытыми треками")
            throw new InvalidOperationException("Metadata editing changed hidden count or visible order.");
        var refusedPartialOrder = false;
        try { await _dialogsView.Edits.EditTrackAsync(_libraryView.State.Collection.Items[0].Track!, 0, 0); }
        catch (SoundCloudException) { refusedPartialOrder = true; }
        if (!refusedPartialOrder || fixture.Playlist.TrackCount != 15)
            throw new InvalidOperationException("A partial web snapshot was overwritten during removal.");
        menu.Show(_collection.CollectionMore);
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
        if (_dialogsView.Editor.Dialog.IsOpen || !menu.IsOpen || fixture.Deleted)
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
        await WaitForLikedLayoutAsync(() => fixture.Deleted && !_dialogsView.Edits.IsPending(_runtime.Api.Session!, fixture.Playlist.Id));
        if (!fixture.Deleted || _navigation.CurrentPage.Value != Page.LibraryPlaylists || _library.LibraryPages["collections"].Items.Any(entry => entry.Playlist?.Id == fixture.Playlist.Id))
            throw new InvalidOperationException("Deleted playlist remained in the library.");
        Console.WriteLine("WEB_PLAYLIST_EDIT_UI_OK: matte glass overlay, four sliding tabs, neutral focus, changed-only save, metadata/privacy confirmation, cancelable staged track edits, pending isolation, reorder/remove, hidden-track protection and inline deletion confirmation/library refresh; fixture only");
    }

    private async Task VerifyShrinkingTabAsync(DialogPageDeck pages, Action select, string preview)
    {
        var outgoing = (UIElement)pages.PageContent(pages.SelectedIndex).Parent!;
        select();
        if (DesktopMotion.PrefersReducedMotion()) return;
        var sampled = false;
        while (pages.Animating && outgoing.Opacity > 0)
        {
            await WaitForLoginFrameAsync();
            if (outgoing.Opacity <= 0) break;
            if (pages.DesiredSize.Height < outgoing.Bounds.Height - 1)
                throw new InvalidOperationException("The shorter tab clipped the outgoing page before it faded.");
            if (!sampled && outgoing.Opacity < .8)
            {
                CaptureUiPreview(preview);
                sampled = true;
            }
        }
        if (!sampled) throw new InvalidOperationException("The outgoing page skipped its fade.");
    }

    private async Task VerifyPlaylistEditorMotionAsync(bool presented = false, nint nativeDisplay = 0)
    {
        var body = (GlassCard)VisualTree.Find(_dialogsView.Editor.Frame, element => element is GlassCard)!;
        foreach (var tab in new[] { 1, 2, 3, 0, 3, 2, 1, 0 })
        {
            var gaps = new List<double>(); var renders = new List<double>();
            var previous = System.Diagnostics.Stopwatch.GetTimestamp();
            var wasMoving = false;
            var edgeErrors = new List<double>(); var distinctHeights = new HashSet<double>();
            var incoming = (UIElement)_dialogsView.Editor.Pages.PageContent(tab).Parent!;
            var caption = VisualTree.Find(_dialogsView.Editor.PageContents[tab], element => element is TextBlock { IsVisible: true }) as TextBlock;
            var midFadeFrames = 0;
            var backdrop = _dialogsView.Editor.Dialog.BackdropVersion; var allocations = _dialogsView.Editor.Dialog.OpticalAllocations;
            var reflections = body.ReflectionRasterizations; var texture = body.OpticalImage;
            var lostGlass = false;
            void Frame()
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                var moving = _dialogsView.Editor.Pages.Animating || _dialogsView.Editor.Frame.Resizing;
                // Polling for completion can request a frame after an idle wait.
                // Measure continuous motion through its final frame, not that idle gap.
                if (moving || wasMoving)
                {
                    gaps.Add(System.Diagnostics.Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                    if (!Window.LastFramePerformanceStats.IsEmpty) renders.Add(Window.LastFramePerformanceStats.FrameMs);
                    distinctHeights.Add(_dialogsView.Editor.Frame.Bounds.Height);
                    if (nativeDisplay != 0 && ReadPlaylistEditorEdgeError(nativeDisplay) is { } error) edgeErrors.Add(error);
                    if (nativeDisplay != 0 && incoming.Opacity is > .45 and < .85 && caption is { ActualHeight: > 0 })
                    {
                        if (ReadWindowTextPeak(nativeDisplay, caption.Bounds.Inflate(24, 0)) > 70) midFadeFrames++;
                    }
                }
                previous = now; wasMoving = moving;
                lostGlass |= _dialogsView.Editor.Pages.ContentOverlaps || !_dialogsView.Editor.Dialog.HasGlassBackdrop ||
                    texture != null && (!ReferenceEquals(texture, body.OpticalImage) || !body.IsOpticsCurrent);
            }
            if (presented) WindowPresentation.FramePresented(Window) += Frame;
            else Window.FrameRendered += Frame;
            try
            {
                _dialogsView.Editor.SelectTab(tab);
                await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
                await WaitForLoginFrameAsync();
            }
            finally
            {
                if (presented) WindowPresentation.FramePresented(Window) -= Frame;
                else Window.FrameRendered -= Frame;
            }
            double P95(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt(Math.Min(values.Count - 1, (int)(values.Count * .95)));
            var renderTiming = renders.Count == 0 ? "n/a" : P95(renders).ToString("F1") + "ms";
            Console.WriteLine($"PLAYLIST_EDITOR_PERF live={presented} pixels={nativeDisplay != 0} tab={tab} frames={gaps.Count} heights={distinctHeights.Count} gap_p95={P95(gaps):F1}ms max={gaps.Max():F1}ms render_p95={renderTiming} edge_samples={edgeErrors.Count} edge_p95_px={P95(edgeErrors):F1} edge_max_px={edgeErrors.DefaultIfEmpty().Max():F1} mid_fade_text={midFadeFrames} reflections={body.ReflectionRasterizations - reflections} allocations={_dialogsView.Editor.Dialog.OpticalAllocations - allocations} address_reflections={_dialogsView.Editor.PermalinkGlass.ReflectionRasterizations}");
            if (nativeDisplay != 0 && caption != null && midFadeFrames == 0)
                throw new InvalidOperationException("Incoming tab text was absent from the native window until the fade completed.");
            if (nativeDisplay != 0 && (edgeErrors.Count < gaps.Count / 2 || P95(edgeErrors) > 2))
                throw new InvalidOperationException("Native card contour did not follow the measured resize geometry.");
            if (nativeDisplay == 0 && (P95(gaps) > 20 || gaps.Max() > 50 || P95(renders) > 16.7) || lostGlass ||
                _dialogsView.Editor.Dialog.BackdropVersion != backdrop || _dialogsView.Editor.Dialog.OpticalAllocations != allocations || body.ReflectionRasterizations != reflections)
                throw new InvalidOperationException("Playlist tab transition exceeded its frame budget, overlapped pages or rebuilt glass.");
        }
    }

    private async Task VerifyPlaylistEditorSizingAsync()
    {
        var basicHeight = _dialogsView.Editor.Frame.Bounds.Height;
        if (basicHeight >= 440 || _dialogsView.Editor.TrackSummary.IsVisible || _dialogsView.Editor.TrackSummary.Text.Length != 0)
            throw new InvalidOperationException("Basic editing still uses the oversized fixed card or retains redundant track copy.");
        var samples = new HashSet<double>();
        var backdrop = _dialogsView.Editor.Dialog.BackdropVersion; var allocations = _dialogsView.Editor.Dialog.OpticalAllocations;
        void Frame()
        {
            if (!_dialogsView.Editor.Frame.Resizing) return;
            samples.Add(Math.Round(_dialogsView.Editor.Frame.Bounds.Height, 1));
            if (_dialogsView.Editor.Pages.ContentOverlaps || Math.Abs(_dialogsView.Editor.Focus.Bounds.Y - _dialogsView.Editor.Frame.Bounds.Y - 24) > .5)
                throw new InvalidOperationException("Resizing duplicated page content or displaced the fixed header inset.");
        }
        Window.FrameRendered += Frame;
        try
        {
            _dialogsView.Editor.SelectTab(3);
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
            if (_dialogsView.Editor.Frame.Bounds.Height >= 320)
                throw new InvalidOperationException("Access did not fit its compact form.");
            _dialogsView.Editor.SelectTab(2);
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
            if (_dialogsView.Editor.Frame.Bounds.Height <= basicHeight + 40)
                throw new InvalidOperationException("Release did not grow to fit the additional settings.");
            await VerifyShrinkingTabAsync(_dialogsView.Editor.Pages, () => _dialogsView.Editor.SelectTab(0), "web-playlist-editor-shrink");
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
            _dialogsView.Editor.SelectTab(1);
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
            while (_dialogsView.Editor.Tracks.Count > 1) _dialogsView.Editor.EditDraftTrack(_dialogsView.Editor.Tracks.Count - 1, 0);
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Frame.Resizing);
            if (_dialogsView.Editor.Frame.Bounds.Height >= 280 || _dialogsView.Editor.TrackSummary.IsVisible || _dialogsView.Editor.Footer.IsVisible ||
                Math.Abs(_dialogsView.Editor.Pages.Bounds.Bottom - _dialogsView.Editor.Frame.Bounds.Bottom) > 1)
                throw new InvalidOperationException("One-track draft retained the tall list viewport, redundant summary or empty footer.");
            CaptureUiPreview("web-playlist-editor-one-track");
            _dialogsView.Editor.SelectTab(2); await Task.Delay(45, _runtime.Lifetime.Token);
            _dialogsView.Editor.SelectTab(3); await Task.Delay(45, _runtime.Lifetime.Token);
            _dialogsView.Editor.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Pages.Animating && !_dialogsView.Editor.Frame.Resizing);
            if (Math.Abs(_dialogsView.Editor.Frame.Bounds.Height - basicHeight) > 1 || samples.Count < 6 ||
                _dialogsView.Editor.Dialog.BackdropVersion != backdrop || _dialogsView.Editor.Dialog.OpticalAllocations != allocations)
                throw new InvalidOperationException("Interrupted resize skipped its intermediate heights, lost the selected page size or rebuilt glass.");
        }
        finally { Window.FrameRendered -= Frame; }
        _dialogsView.Editor.Close(); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.IsVisible);
        _dialogsView.Editor.Open(); await WaitForLikedLayoutAsync(() => !_dialogsView.Editor.Dialog.Running);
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
            JsonSerializer.SerializeToDocument(new { collection = Deleted ? Array.Empty<SoundCloudPlaylist>() : [Playlist] },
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
