using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Settles both viewers before restoring scroll on a virtualized page.</summary>
internal sealed class PageScrollRestorer
{
    internal double? PendingOffset { get; private set; }

    internal void Restore(double offset, ScrollViewer shellScroll, ShellPageScroll shellPageScroll,
        Window window, Action refreshSearchLayout)
    {
        PendingOffset = offset;
        try
        {
            if (offset == 0 && shellScroll.VerticalOffset != 0) shellScroll.SetScrollOffsets(0, 0);
            // Select the destination's inner viewer before arranging either viewport.
            shellPageScroll.Refresh(scheduleFrame: false);
            if (offset == 0) return;
            // The shell can only clamp against the new page after its virtualized
            // list has been arranged. Settle both scroll viewers before painting.
            for (var pass = 0; pass < 8; pass++)
            {
                window.PerformLayout();
                refreshSearchLayout();
                shellPageScroll.Refresh(scheduleFrame: false);
                if (!shellPageScroll.IsReady) continue;
                var target = Math.Min(offset, SmoothScroll.Maximum(shellScroll));
                if (Math.Abs(shellScroll.VerticalOffset - target) < .5) return;
                shellScroll.SetScrollOffsets(0, target);
                shellPageScroll.Refresh(scheduleFrame: false);
            }
            window.PerformLayout();
        }
        finally { PendingOffset = null; }
    }
}
