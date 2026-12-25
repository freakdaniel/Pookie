using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class TrackRows
{
    // Realize secondary controls on first interaction, then reuse them as rows
    // recycle. Scrolling untouched rows and miniature previews stays inexpensive.
    private void EnsureCompactTrackActions(CompactTrackRow row)
    {
        if (row.More != null) return;
        var repostIcon = Icons.View("repeat", 18, ShellAppearance.MutedIcon).Center();
        var repost = TrackButtons.Icon(repostIcon, () => { if (row.Track is { } track) Ui.Runtime.Run(() => Ui.Social.ToggleTrackRepostAsync(track)); }, TrackButtons.Text, 32).Hint(UiText.Get("reposts.action.repost"));
        var share = Ui.DialogsView.ShareDialog.TrackButton(() => row.Track, TrackButtons.Text, 32);
        var more = TrackButtons.Icon(Icons.View("dots-three", 20), () => { }, TrackButtons.Text, 32).Hint(UiText.Get("common.more"));
        more.Click += () => PopupAppearance.MenuFor(row.Root).Toggle(more, layoutRoot: row.Trailing);
        var extras = new StackPanel().Horizontal().Spacing(4).Children(repost, share).IsVisible(row.Root.ActualWidth >= CompactTrackTail.FullActionsThreshold);
        row.Actions.Content = new StackPanel().Horizontal().Spacing(4).Right().CenterVertical().Children(extras, more);
        row.ExtraActions = extras; row.More = more; row.Repost = repost; row.RepostIcon = repostIcon;
        row.ActionButtons = [repost, share, more];
        foreach (var button in row.ActionButtons) TrackCompactActionFocus(row, button);
    }

    private void TrackCompactActionFocus(CompactTrackRow row, Button button)
    {
        KeyboardFocusFeedback.Attach(button);
        button.GotFocus += () => RefreshCompactTrackRow(row);
        button.LostFocus += () => Application.Current.Dispatcher?.BeginInvoke(() => RefreshCompactTrackRow(row));
        button.MouseDown += _ => RefreshCompactTrackRow(row);
        button.MouseUp += _ => RefreshCompactTrackRow(row);
        button.KeyDown += _ => RefreshCompactTrackRow(row);
    }
}
