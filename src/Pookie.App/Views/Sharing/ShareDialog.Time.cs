using Pookie.Localization;
using System.Globalization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal Button TimeAction = null!, TimeApply = null!, TimeReset = null!;
    internal TextBlock TimeLabel = null!;
    private Grid TimeGrid = null!;
    internal ShareTimeFields TimeFields = null!;
    private FrameworkElement HoursPart = null!, MinutesPart = null!, HoursColon = null!, MinutesColon = null!;
    internal Border TimePrefix = null!;
    internal TextBox Hours = null!, Minutes = null!, Seconds = null!;
    internal InAppPopup? TimePopup;
    internal int? StartSeconds;
    private bool settingShareTime;
    internal readonly AnimationClock TimeMotion = new(TimeSpan.FromMilliseconds(260), Easing.CubicBezier(.2, 0, 0, 1));

    private Button ShareTimeButton()
    {
        TimeLabel = new TextBlock().FontSize(13).SemiBold().CenterVertical();
        TimePrefix = new Border().Width(0).Opacity(0).ClipToBounds().Child(TimeLabel);
        TimeAction = TrackButtons.Icon(new StackPanel().Horizontal().Center().Children(
            TimePrefix, Icons.View("clock", 20)), ToggleTime, TrackButtons.Text, 48).Hint(UiText.Get("common.timestamp"));
        ((MaterialTrackButton)TimeAction).UseListStateLayer();
        return TimeAction;
    }

    private void UpdateShareTimeLabel(bool animate = true)
    {
        TimeMotion.Stop();
        var selected = StartSeconds.HasValue;
        var targetWidth = 0d;
        if (selected)
        {
            var text = TrackText.FormatTime(StartSeconds!.Value);
            if (TimeLabel.Text != text) TimePrefix.Opacity = 0;
            TimeLabel.Text = text; TimeLabel.Width = double.NaN;
            TimeLabel.Measure(new Size(double.PositiveInfinity, 48));
            TimeLabel.Width = TimeLabel.DesiredSize.Width;
            targetWidth = TimeLabel.DesiredSize.Width + 8;
        }
        TimeAction.Hint(selected ? UiText.Compose($"{UiText.Get("common.timestampPrefix")}{TimeLabel.Text}{UiText.Get("shortcuts.edit.suffix")}") : UiText.Get("common.timestamp"));
        var fromWidth = TimePrefix.Width; var fromOpacity = TimePrefix.Opacity;
        void Present(double amount)
        {
            var width = fromWidth + (targetWidth - fromWidth) * amount;
            TimePrefix.Width = width;
            TimePrefix.Opacity = fromOpacity + ((selected ? 1 : 0) - fromOpacity) * amount;
            TimeAction.Width = 48 + width;
        }
        if (!animate || !Dialog.IsOpen) Present(1);
        else { TimeMotion.TickCallback = Present; TimeMotion.Start(); }
    }

    internal void ToggleTime()
    {
        if (TimePopup?.IsOpen == true) { TimePopup.Close(); return; }
        if (!TimeAction.IsEnabled || Target?.Track is not { } track) return;
        if (TimePopup == null) CreateShareTimePopup();
        var hours = track.DurationSeconds >= 3600;
        Hours.IsVisible = HoursPart.IsVisible = HoursColon.IsVisible = hours;
        Minutes.IsVisible = MinutesPart.IsVisible = MinutesColon.IsVisible = true;
        TimeGrid.Columns(hours ? "72,16,72,16,72" : "0,0,72,16,72");
        var seconds = StartSeconds ?? 0;
        settingShareTime = true;
        Hours.Text = (seconds / 3600).ToString("00", CultureInfo.InvariantCulture);
        Minutes.Text = (seconds / 60 % 60).ToString("00", CultureInfo.InvariantCulture);
        Seconds.Text = (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        settingShareTime = false;
        TimeFields.SetInvalid(false, false);
        TimeReset.IsEnabled = StartSeconds.HasValue;
        ValidateShareTime();
        var first = hours ? Hours : Minutes;
        TimePopup!.ShowPopup(TimeAction, first);
        first.SelectAll();
    }

    private void CreateShareTimePopup()
    {
        TextBox Field(int length) => new TextBox().MaxLength(length).FontSize(24)
            .Width(72).Height(56).Padding(10, 8).CornerRadius(12).Background(TrackButtons.TonalSurface)
            .Foreground(TrackButtons.OnSurface).BorderThickness(0);
        Hours = Field(6); Minutes = Field(2); Seconds = Field(2);
        FrameworkElement Part(TextBox field, string label) => new StackPanel().Vertical().Spacing(6).Children(
            field, new TextBlock().Text(label).FontSize(11).Foreground(TextAppearance.Secondary).CenterHorizontal());
        TextBlock Colon() => new TextBlock().Text(":").FontSize(24).Height(56).VerticalTextAlignment(TextAlignment.Center).CenterHorizontal();
        HoursPart = Part(Hours, UiText.Get("units.hours")); MinutesPart = Part(Minutes, UiText.Get("units.minutes"));
        HoursColon = Colon(); MinutesColon = Colon();
        TimeGrid = new Grid().Columns("72,16,72,16,72").Children(HoursPart, HoursColon.Column(1),
            MinutesPart.Column(2), MinutesColon.Column(3), Part(Seconds, UiText.Get("units.seconds")).Column(4));
        TimeFields = new ShareTimeFields(TimeGrid, Hours, Minutes, Seconds).CenterHorizontal();
        TimeReset = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.reset")).FontSize(13).Foreground(TrackButtons.OnSurface), () => ApplyTime(null), TrackButtons.Text);
        TimeApply = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.done")).FontSize(13).SemiBold().Foreground(TrackButtons.OnPrimary), CommitTime, TrackButtons.Filled);
        var card = new GlassCard { HoverEnabled = false }.MaxWidth(300).Background(PopupAppearance.Surface).BorderThickness(1)
            .BorderBrush(TrackButtons.TonalSurface).CornerRadius(20).Padding(20).Child(
                new StackPanel().Vertical().Spacing(16).Children(new TextBlock().Text(UiText.Get("common.timestamp")).FontSize(16).SemiBold().CenterHorizontal(),
                    TimeFields,
                    new StackPanel().Horizontal().Spacing(8).CenterHorizontal().Children(TimeReset, TimeApply)));
        TimePopup = new InAppPopup();
        TimePopup.InitializePopup(card, () => TimeAction.Bounds, () => MenuPlacement.Below, alignCenter: true);
        foreach (var field in new[] { Hours, Minutes, Seconds })
        {
            field.OnTextChanged(_ => { if (!settingShareTime) ValidateShareTime(); });
            field.GotFocus += field.SelectAll;
            field.LostFocus += () => field.Select(field.SelectionStart, 0);
        }
    }

    private bool TryShareTime(out int seconds)
    {
        seconds = 0;
        if (Target?.Track is not { } track || !double.IsFinite(track.DurationSeconds) || track.DurationSeconds <= 0) return false;
        var parts = new[] { Hours.IsVisible ? Hours.Text : "0", Minutes.IsVisible ? Minutes.Text : "0", Seconds.Text };
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 0 ||
                index > 0 && value > 59 || seconds > (int.MaxValue - value) / 60) return false;
            seconds = seconds * 60 + value;
        }
        return seconds <= track.DurationSeconds;
    }

    private void ValidateShareTime()
    {
        var valid = TryShareTime(out _);
        TimeApply.IsEnabled = valid;
        TimeFields.SetInvalid(!valid);
    }

    internal void CommitTime() { if (TryShareTime(out var seconds)) ApplyTime(seconds); }

    internal void ApplyTime(int? seconds)
    {
        StartSeconds = seconds; TimePopup?.Close();
        UpdateShareTimeLabel(); RefreshLink();
    }

    private bool HandleShareTimeKey(KeyEventArgs e)
    {
        if (TimePopup?.IsOpen != true) return false;
        if (e.Key == Key.Escape) { TimePopup.Close(); e.Handled = true; }
        else if (e.Key == Key.Enter) { CommitTime(); e.Handled = true; }
        else if (e.Key == Key.Tab)
        {
            UIElement[] stops = [Hours, Minutes, Seconds, TimeReset, TimeApply];
            stops = stops.Where(element => element.IsVisible && element.IsEffectivelyEnabled).ToArray();
            var index = Array.IndexOf(stops, context.Window().FocusManager.FocusedElement);
            var direction = e.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
            stops[(index + direction + stops.Length) % stops.Length].Focus(); e.Handled = true;
        }
        return true;
    }
}
