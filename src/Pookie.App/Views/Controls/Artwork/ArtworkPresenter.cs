using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using System.Runtime.CompilerServices;

namespace Pookie.App;

/// <summary>Owns cover placeholders, loading animations and the playback overlays of live cards.</summary>
internal sealed class ArtworkPresenter(ArtworkLoader images, Func<bool> deferGlass)
{
    // A cover owns its loading layer. Registering it must not keep removed sidebar cards alive.
    internal readonly ConditionalWeakTable<Image, ArtworkPresentation> Layers = new();
    private readonly ConditionalWeakTable<Image, TrackArtworkOverlay> artworkPlayback = new();
    internal sealed class ArtworkPresentation(Grid root, Image cover, LibrarySkeleton skeleton)
    {
        internal LibrarySkeleton Skeleton { get; } = skeleton;
        internal bool CanFadeLoading => Skeleton.Translucent && Skeleton.IsVisible;
        internal bool FadingSkeleton { get; private set; }
        internal bool LoadingMotionPaused { get; private set; }
        private Image? placeholder;
        private AnimationClock? fade;

        internal void SetLoadingMotionPaused(bool paused)
        {
            if (LoadingMotionPaused == paused) return;
            LoadingMotionPaused = paused;
            if (paused) StopReveal();
            Skeleton.SetActive(!paused && Skeleton.IsVisible && cover.Source == null);
        }

        internal void Reveal(string fallback, bool fromSkeleton)
        {
            StopReveal();
            UIElement outgoing;
            if (fromSkeleton)
            {
                FadingSkeleton = true;
                cover.Opacity = 0;
                outgoing = Skeleton;
            }
            else
            {
                placeholder = new Image { IsHitTestVisible = false, VectorCacheMode = ImageVectorCacheMode.Direct }
                    .Source(Icons.Source(fallback)).StretchMode(cover.StretchMode);
                root.Insert(1, placeholder);
                outgoing = placeholder;
            }
            fade = new(TimeSpan.FromMilliseconds(180), Easing.CubicBezier(.2, 0, 0, 1))
            {
                TickCallback = progress =>
                {
                    outgoing.Opacity = 1 - progress;
                    if (fromSkeleton) cover.Opacity = progress;
                },
                CompletedCallback = StopReveal
            };
            fade.Start();
        }

        internal void StopReveal()
        {
            fade?.Stop();
            fade = null;
            if (FadingSkeleton)
            {
                FadingSkeleton = false;
                cover.Opacity = 1;
                Skeleton.IsVisible = false;
                Skeleton.Opacity = 1;
            }
            if (placeholder is not { } overlay) return;
            placeholder = null;
            root.Remove(overlay);
            overlay.Dispose();
        }
    }

    internal Grid ArtworkLayer(Image cover) => ArtworkLayer(cover, queueArtwork: false);

    internal Grid ArtworkLayer(Image cover, bool queueArtwork)
    {
        cover.VectorCacheMode = ImageVectorCacheMode.Direct;
        var skeleton = new LibrarySkeleton { ArtworkOnly = true, Translucent = queueArtwork, IsVisible = false };
        var root = new Grid().Columns("*").Rows("*").Children(cover, skeleton);
        Layers.Add(cover, new(root, cover, skeleton));
        return root;
    }

    internal TrackArtworkOverlay CreateCoverPlayback(Image cover, Action play, double size = 46, int? glyphSize = null, Color? scrim = null, string? actionGlyph = null)
    {
        var glass = new CoverGlassBackdrop(cover, centeredSampleSize: size + 48);
        var overlay = new TrackArtworkOverlay(glass, play, size, ownsGlass: true, glyphSize: glyphSize,
            scrim: scrim ?? Color.FromArgb(64, 0, 0, 0), actionGlyph: actionGlyph,
            deferGlass: deferGlass);
        artworkPlayback.Add(cover, overlay);
        return overlay;
    }

    internal void SetCardArtwork(Image cover, ImageSource? source, string? url, string fallback = Icons.MissingTrackArtwork, bool finished = false)
    {
        var placeholder = Icons.Source(fallback);
        var canLoad = images.CanShowSkeleton(url, finished && source == null);
        var wasPlaceholder = ReferenceEquals(cover.Source, placeholder);
        var pending = !finished && source == null && canLoad && !wasPlaceholder;
        IImageSource? next = source != null ? source : pending ? null : placeholder;
        Layers.TryGetValue(cover, out var presentation);
        if (!ReferenceEquals(cover.Source, next))
        {
            var fromSkeleton = !pending && cover.Source == null && presentation?.CanFadeLoading == true;
            if (presentation is { LoadingMotionPaused: false } && (fromSkeleton || source != null && wasPlaceholder) &&
                cover.FindVisualRoot() is Window)
                presentation?.Reveal(fallback, fromSkeleton);
            else presentation?.StopReveal();
            cover.Source = next;
            if (artworkPlayback.TryGetValue(cover, out var overlay)) overlay.ArtworkChanged();
        }
        if (presentation?.Skeleton is { } skeleton)
        {
            skeleton.IsVisible = pending || presentation.FadingSkeleton;
            skeleton.SetActive(pending && !presentation.LoadingMotionPaused);
        }
    }

    internal void StopCardArtwork(Image cover)
    {
        if (!Layers.TryGetValue(cover, out var presentation)) return;
        presentation.StopReveal();
        presentation.Skeleton.SetActive(false);
        presentation.Skeleton.IsVisible = false;
    }

    internal void ClearCardArtwork(Image cover)
    {
        StopCardArtwork(cover);
        cover.Source = null;
    }

    internal void SetCollectionArtwork(Image cover, LibraryItem item, ImageSource? source = null, bool finished = false) =>
        SetCardArtwork(cover, source ?? images.CachedCollectionArtwork(item), ArtworkLoader.CollectionArtworkUrl(item),
            item.User != null ? "user-circle" : item.Track != null ? Icons.MissingTrackArtwork : "music-notes", finished);
}
