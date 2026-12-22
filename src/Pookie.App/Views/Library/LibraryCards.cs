using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Shared layout measurements and effects for cards in the library and on other pages.</summary>
internal static class LibraryCards
{
    internal const int CompactCardFooter = 48, CompactCardRowGap = 16;

    internal static CoverGlassBackdrop AttachCardGlass(TrackPageColumns card, Image artwork, bool deferRefraction = false)
    {
        var backdrop = new CoverGlassBackdrop(artwork, card, deferRefraction: deferRefraction);
        VisualTree.Visit(card, element =>
        {
            if (element is MaterialTrackButton button) button.AttachGlassBackdrop(backdrop);
            if (element is ExpandedGlassSurface surface) surface.SetBackdrop(backdrop);
        });
        return backdrop;
    }

    internal static void ClearLikedItemMotion(TemplateContext context)
    {
        var motion = context.Get<LibraryItemMotion>("liked-motion");
        motion.TrackId = null; motion.ResetMotion();
    }
}
