using Pookie.Localization;
using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

/// <summary>Chat navigation button with its unread badge and accessible hint.</summary>
internal sealed class ChatHeaderView
{
    internal HeaderButton Button { get; }
    internal Border Badge { get; }
    internal TextBlock Count { get; }

    internal ChatHeaderView(Action navigate, Color normal, Color hover)
    {
        var glyph = Icons.TintableView("chat-circle", 24, out var ink);
        Count = new TextBlock().FontSize(10).Bold().Foreground(Color.White).Center();
        Badge = new Border().Background(Color.FromRgb(224, 50, 65)).CornerRadius(9)
            .MinWidth(18).Height(18).Padding(4, 0).Top().Right().Margin(0, -3, -3, 0)
            .IsHitTestVisible(false).Child(Count);
        Button = new HeaderButton(new CornerRadius(ShellHeader.AccountButtonSize / 2));
        var animatedGlyph = Button.WithActivationMotion(glyph, progress =>
        {
            var bounce = MathF.Sin(2 * MathF.PI * progress) * (1 - progress);
            return Matrix3x2.CreateScale(1 + .14f * bounce, 1 - .14f * bounce) * Matrix3x2.CreateTranslation(0, 2.6f * bounce);
        }, durationMs: 440, easing: Easing.Linear);
        Button.Width(ShellHeader.AccountButtonSize).Height(ShellHeader.AccountButtonSize).CenterVertical()
            .Content(new Grid().Columns("*").Rows("*").Children(animatedGlyph.Center(), Badge))
            .OnClick(navigate);
        Button.UseAnimatedInk(ink, normal, hover, Color.White);
    }

    internal void UpdateBadge(string count)
    {
        if (Count.Text == count && Badge.IsVisible == (count.Length > 0)) return;
        Count.Text = count;
        Badge.IsVisible = count.Length > 0;
        Button.Hint(count.Length > 0 ? UiText.Format("chats.badge.unread", count): UiText.Get("header.chats"));
    }
}
