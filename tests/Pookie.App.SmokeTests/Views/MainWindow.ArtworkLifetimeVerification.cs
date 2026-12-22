using System.Diagnostics;
using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private LibrarySkeleton ArtworkSkeleton(Image image) => _artwork.Covers.Layers.TryGetValue(image, out var presentation)
        ? presentation.Skeleton : throw new InvalidOperationException("Artwork skeleton is not registered.");

    private async Task VerifyArtworkLifetimeAsync()
    {
        _playback.PollTimer.Stop();
        try
        {
            await Task.Yield();
            for (var batch = 0; batch < 3; batch++)
            {
                var removed = CreateRemovedArtworkCards(pending: batch == 1);
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                var retained = removed.Count(reference => reference.IsAlive);
                using var process = Process.GetCurrentProcess();
                Console.WriteLine($"ARTWORK_LIFETIME: batch={batch + 1}; retained={retained}/100; rss_mib={process.WorkingSet64 / 1048576d:F1}; managed_mib={GC.GetTotalMemory(false) / 1048576d:F1}");
                if (retained != 0) throw new InvalidOperationException("Removed collection artwork retained its card and pixels.");
                await Task.Yield();
            }
            // Live controls must keep their loading registration across collection.
            var image = new Image(); var layer = _artwork.Covers.ArtworkLayer(image);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            if (!_artwork.Covers.Layers.TryGetValue(image, out _)) throw new InvalidOperationException("Live artwork lost its skeleton.");
            var skeleton = ArtworkSkeleton(image);
            skeleton.SetActive(true);
            if (skeleton.Running) throw new InvalidOperationException("Detached artwork started an infinite clock.");
            _track.Details.Playlists.Add(layer);
            if (!skeleton.Running) throw new InvalidOperationException("Attached loading artwork did not start its shimmer.");
            _track.Details.Playlists.Clear();
            if (skeleton.Running) throw new InvalidOperationException("Removed artwork retained its shimmer.");
            _track.Details.Playlists.Add(layer);
            if (!skeleton.Running) throw new InvalidOperationException("Reattached loading artwork did not resume its shimmer.");
            _track.Details.Playlists.Clear();
            _artwork.Covers.StopCardArtwork(image); layer.Dispose();
            VerifyRecycledArtworkLifetime();
            VerifyChatMenuOwnership();
            await VerifyUnrestoredVoiceDraftRetentionAsync();
            await VerifyVoiceStartupOwnershipAsync();
            VerifyOffscreenTextGpuLifetime();
            await VerifyGlassGpuLifetimeAsync();
            await VerifyAnimatedIconLifetimeAsync();
            await VerifyChatShutdownOwnershipAsync();
            Console.WriteLine("ARTWORK_LIFETIME_OK: removed sidebar cards/pixels collect; live skeletons remain registered");
        }
        catch (Exception error) { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("ARTWORK_LIFETIME_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private void VerifyRecycledArtworkLifetime()
    {
        using var grid = _library.CreateCollectionGrid(preview: false);
        using var context = new TemplateContext();
        using var card = grid.ItemTemplate!.Build(context);
        var row = _rows.CreateCompactTrackRow();
        var sources = ReleaseRecycledArtwork(grid.ItemTemplate, card, context, row);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        if (sources.Any(source => source.IsAlive))
            throw new InvalidOperationException("Recycled collection card or compact row retained its old cover.");
        GC.KeepAlive(card);
        GC.KeepAlive(row);
        _rowState.CompactTrackRows.Remove(row);
        row.Root.Dispose();
        Console.WriteLine("RECYCLED_ARTWORK_LIFETIME_OK: unbound card and row released their covers");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference[] ReleaseRecycledArtwork(IDataTemplate template, FrameworkElement card, TemplateContext context, CompactTrackRow row)
    {
        var item = new LibraryItem("fixture", "Artwork fixture", "", null);
        template.Bind(card, item, 0, context);
        var cover = context.Get<Image>("cover");
        var cardSource = ImageSource.FromBgraPixels(500, 500, new byte[500 * 500 * 4]);
        _artwork.Covers.SetCardArtwork(cover, cardSource, null);
        template.Unbind(card, item, 0, context);

        _rows.BindCompactTrackRow(row, new SoundCloudTrack { Id = -1, Title = "Artwork fixture" }, loadArtwork: false);
        var rowSource = ImageSource.FromBgraPixels(500, 500, new byte[500 * 500 * 4]);
        _artwork.Covers.SetCardArtwork(row.Cover, rowSource, null);
        _rows.BindCompactTrackRow(row, null);
        return [new WeakReference(cardSource), new WeakReference(rowSource)];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference[] CreateRemovedArtworkCards(bool pending)
    {
        var removed = new WeakReference[100];
        for (var i = 0; i < removed.Length; i++)
        {
            // Same creation path as the sidebar, bypassing download/caches and optionally removing mid-shimmer.
            var card = _library.CreateCollectionCardView(responsive: true);
            card.Cover.Source = ImageSource.FromBgraPixels(500, 500, new byte[500 * 500 * 4]);
            if (pending)
            {
                _track.Details.Playlists.Add(card.Root);
                ArtworkSkeleton(card.Cover).SetActive(true);
                if (!ArtworkSkeleton(card.Cover).Running) throw new InvalidOperationException("Pending-card fixture did not start its shimmer.");
            }
            removed[i] = new WeakReference(card.Cover);
        }
        if (pending) _track.Details.Playlists.Clear();
        return removed;
    }
}
