using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal enum LoginButtonState
{
    /// <summary>Ready to start login</summary>
    Idle,
    /// <summary>Waiting for authorization</summary>
    Waiting,
    /// <summary>Establishing the session</summary>
    Connecting
}

/// <summary>Sign-in form, busy indicator and the transition between connection states</summary>
internal sealed class LoginView
{
    private static readonly Color LoginPaper = Color.FromRgb(239, 239, 239);
    private readonly PathShape glyph;
    internal ObservableValue<bool> Busy { get; } = new(false);
    internal Border Root { get; }
    internal StackPanel Content { get; }
    internal FrameworkElement Brand { get; }
    internal Button Button { get; }
    internal TextBlock Error { get; }
    internal LoadingSpinner Spinner { get; }
    internal TransitionContentControl LabelHost { get; }
    internal TextBlock Label { get; private set; } = null!;
    internal LoginButtonState State { get; private set; }

    internal LoginView(string brandFontFamily, Color surface, Action signIn)
    {
        glyph = new PathShape().Width(18).Height(18).Stroke(LoginPaper, 2)
            .CenterHorizontal().CenterVertical();
        glyph.Transitions = [Transition.Create(UIElement.OpacityProperty, 180, Easing.CubicBezier(0.2, 0, 0, 1))];
        Spinner = new LoadingSpinner().Width(22).Height(22).IsActive(false).CenterHorizontal().CenterVertical();
        Spinner.Opacity = 0;
        Spinner.Transitions = [Transition.Create(UIElement.OpacityProperty, 180, Easing.CubicBezier(0.2, 0, 0, 1))];
        LabelHost = new TransitionContentControl
        {
            Transition = ContentTransition.CreateSlide(SlideDirection.Up, durationMs: 220)
        };
        var labelViewport = new Border().Height(22).CenterVertical().ClipToBounds().Child(LabelHost);
        Button = TrackButtons.Action(new Grid().Columns("36,*,36").Rows("*").Spacing(6).Children(
                Icons.SoundCloudMark(36).CenterVertical().Column(0),
                labelViewport.Column(1),
                new Grid().Columns("*").Rows("*").Column(2).Children(glyph, Spinner)),
                signIn, TrackButtons.Glass, 58)
            .Width(352).Padding(16, 10).BindIsEnabled(Busy, busy => !busy);
        SetState(LoginButtonState.Idle);
        Busy.Changed += RefreshLoginButtonActivity;

        Brand = new StackPanel().Horizontal().Spacing(16).CenterHorizontal().Children(
            Icons.LogoMark(58, 56).Fill(LoginPaper).CenterVertical(),
            new TextBlock().Text("Pookie").FontFamily(brandFontFamily).FontSize(44).Foreground(LoginPaper).CenterVertical());
        Error = new TextBlock().FontSize(13).Foreground(Color.FromRgb(255, 177, 193))
            .TextAlignment(TextAlignment.Center).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        Content = new StackPanel().Vertical().Spacing(36).Width(400).CenterHorizontal().CenterVertical().Children(
            Brand,
            new StackPanel().Vertical().Spacing(14).Children(
                new TextBlock().Text(UiText.Get("auth.welcome")).FontSize(34).Bold().Foreground(LoginPaper)
                    .TextAlignment(TextAlignment.Center).TextWrapping(TextWrapping.Wrap),
                new TextBlock().Text(UiText.Get("auth.welcome.description"))
                    .FontSize(15).Foreground(Color.FromArgb(191, 255, 255, 255))
                    .TextAlignment(TextAlignment.Center).TextWrapping(TextWrapping.Wrap)),
            new StackPanel().Vertical().Spacing(14).Children(Button.CenterHorizontal(), Error));
        var composition = new Grid().Columns("*").Rows("*").Children(Content);
        Root = new Border().Background(surface).ClipToBounds().Child(composition);
        Root.IsVisible = false;
        Root.IsHitTestVisible = false;
        Root.Opacity = 0;
    }

    internal void SetState(LoginButtonState state)
    {
        if (Label != null && State == state) return;
        State = state;
        var label = state switch
        {
            LoginButtonState.Waiting => UiText.Get("auth.status.waiting"),
            LoginButtonState.Connecting => UiText.Get("auth.status.signingIn"),
            _ => UiText.Get("auth.signIn")
        };
        Label = new TextBlock().Text(label).FontSize(15).SemiBold().Foreground(LoginPaper)
            .CenterHorizontal().CenterVertical();
        LabelHost.Content = Label;
        glyph.Data("M 2 16 L 16 2 M 4 2 L 16 2 L 16 14");
        RefreshLoginButtonActivity();
    }

    private void RefreshLoginButtonActivity()
    {
        var waiting = State != LoginButtonState.Idle;
        Spinner.Opacity = waiting ? 1 : 0;
        Spinner.IsActive = waiting && Busy.Value;
        glyph.Opacity = waiting ? 0 : 1;
    }

    internal void SetError(string? error)
    {
        Error.Text = error ?? "";
        Error.IsVisible = error != null;
    }

    internal void BeginReveal(bool fromStartup)
    {
        SetState(LoginButtonState.Idle);
        Root.IsVisible = true;
        Root.IsHitTestVisible = false;
        Content.Opacity = Brand.Opacity = 0;
        Root.Opacity = fromStartup ? 1 : 0;
    }

    internal void Reveal(double progress, bool fromStartup)
    {
        if (!fromStartup) Root.Opacity = progress;
        Brand.Opacity = Math.Clamp(progress * 1.5, 0, 1);
        var contentProgress = Math.Clamp((progress - 0.18) / 0.82, 0, 1);
        Content.Opacity = contentProgress;
        Content.Margin = new Thickness(0, 30 * (1 - contentProgress), 0, 0);
    }
}
