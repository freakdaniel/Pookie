using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

// Keep the public menu model on the owner for command metadata and recycling.
// App-owned rows provide the same animated state layers as the chat menu;
// The chat overlay owns painting, placement and animated dismissal.
internal sealed class AnimatedContextMenu : InAppPopup
{
    internal ContextMenu Model { get; }
    internal IList<MenuEntry> Items => Model.Items;
    internal bool HideUnavailableItems { get; set; }
    internal UIElement? PlacementTarget { get; private set; }
    internal GlassCard Card { get { EnsureContent(); return card!; } }
    internal IReadOnlyList<Button> Buttons => confirmationButtons ?? (IReadOnlyList<Button>)buttons;
    internal Command? ConfirmationCommand { get; set; }
    private Button[]? confirmationButtons;
    private AnimationClock? pageMotion;
    private ScrollViewer? scroller;
    private GlassCard? card;
    private StackPanel? rows;
    private readonly List<Button> buttons = [];
    private HashSet<Command>? dialogCommands;
    private MenuEntry[] rendered = [];
    private Window? sourceWindow;
    private CommandTarget commandTarget;
    private AnimatedContextMenu? parent, child;
    private Point? pointer;
    private UIElement? triggerLayoutRoot;

    internal AnimatedContextMenu(MenuPlacement placement, Point offset, Menu? model = null)
    {
        Model = model == null ? new ContextMenu() : new ContextMenu(model);
        Model.Placement = placement; Model.PlacementOffset = offset;
        Model.ItemPadding = new Thickness(12, 0);
    }

    private void EnsureContent()
    {
        if (card != null) return;
        // Hundreds of comments can own menus. Allocate rows, glass and animation
        // only when one is actually opened; keep them for that owner's reuse.
        rows = new StackPanel().Vertical().Spacing(0);
        scroller = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).CornerRadius(0).Content(rows);
        card = new GlassCard(PopupAppearance.AppBackground) { HoverEnabled = false }.Background(PopupAppearance.Surface)
            .CornerRadius(PopupAppearance.Radius).Padding(PopupAppearance.Padding).FontSize(14).MinWidth(224).Focusable(true)
            .Child(scroller);
        card.MaxWidth = 360; card.MaxHeight = 520;
        InitializePopup(card, Anchor, () => pointer != null ? MenuPlacement.Pointer : Model.Placement,
            keepTriggerClear: () => triggerLayoutRoot != null);
    }

    internal AnimatedContextMenu Item(Command command, bool opensDialog = false)
    {
        Model.Item(command);
        if (opensDialog) (dialogCommands ??= []).Add(command);
        return this;
    }
    internal AnimatedContextMenu Item(string text, bool isEnabled = true) { Model.AddItem(text, isEnabled); return this; }
    internal AnimatedContextMenu Separator() { Model.AddSeparator(); return this; }

    internal void Show(UIElement owner) => Show(owner, null);
    internal void Toggle(UIElement owner, Point? pointer = null, UIElement? layoutRoot = null)
    {
        if (IsOpen && ReferenceEquals(PlacementTarget, owner)) { Close(); return; }
        Show(owner, pointer, pointer == null && Model.Placement == MenuPlacement.Below ? layoutRoot ?? owner : null);
    }
    internal void Show(UIElement owner, Point? pointer, UIElement? triggerLayoutRoot = null)
    {
        if (owner.FindVisualRoot() is not Window window) return;
        sourceWindow = window; PlacementTarget = owner;
        this.pointer = pointer;
        this.triggerLayoutRoot = triggerLayoutRoot;
        commandTarget = parent?.commandTarget ?? window.CommandRouter.CaptureTarget(owner);
        if (confirmationButtons != null || pageMotion?.IsRunning == true)
        {
            pageMotion?.Stop();
            confirmationButtons = null;
            scroller!.VerticalScroll = ScrollMode.Auto;
            scroller.Content = rows;
            Card.Width = Card.Height = double.NaN;
            rows!.Opacity = 1;
        }
        BuildRows();
        if (HideUnavailableItems && buttons.Count == 0) { Close(); return; }
        ShowPopup(owner, Card);
    }

    private Rect Anchor()
    {
        var anchor = PlacementTarget?.Bounds ?? Rect.Empty;
        if (triggerLayoutRoot is { } root && sourceWindow is { } window && root.FindVisualRoot() == window)
        {
            // Follow layout and scrolling, but ignore hover transforms inside the chosen ancestor.
            var local = new Rect(anchor.X - root.Bounds.X, anchor.Y - root.Bounds.Y, anchor.Width, anchor.Height);
            anchor = root.TranslateRect(local, window);
        }
        if (pointer != null || Model.Placement == MenuPlacement.Pointer)
        { var position = pointer ?? new Point(anchor.X, anchor.Bottom); anchor = new(position.X, position.Y, 0, 0); }
        var offset = Model.PlacementOffset;
        return new(anchor.X + offset.X, anchor.Y + offset.Y, anchor.Width, anchor.Height);
    }

    private void BuildRows()
    {
        EnsureContent();
        foreach (var item in Items.OfType<MenuItem>())
        {
            var translated = UiText.Refresh(item.Text);
            if (!ReferenceEquals(translated, item.Text)) item.SetCurrentValue(MenuItem.TextProperty, translated);
        }
        IEnumerable<MenuEntry> entries = HideUnavailableItems ? Items.Where(IsAvailable).ToArray() : Items;
        if (rendered.SequenceEqual(entries)) return;
        foreach (var element in rows!.Children.OfType<Control>().ToArray()) { rows.Remove(element); element.Dispose(); }
        buttons.Clear(); rendered = entries as MenuEntry[] ?? entries.ToArray();
        foreach (var entry in rendered)
        {
            if (entry is not MenuItem item)
            {
                rows.Add(new Border().Height(1).Margin(8, 4).Background(Color.FromRgb(56, 56, 62))); continue;
            }
            var label = new TextBlock().FontSize(14).CenterVertical().TextTrimming(TextTrimming.CharacterEllipsis);
            label.SetBinding(TextBlock.TextProperty, item, MenuItem.TextProperty,
                text => UiText.Refresh(text.Length == 0 ? item.Command?.Text ?? "" : text).Replace("_", ""));
            var line = new StackPanel().Horizontal().Spacing(12);
            if ((item.Icon ?? item.Command?.Icon) is { } icon)
                line.Children(icon.Build(new IconTemplateSize(PopupAppearance.IconSize,
                    (int)Math.Ceiling(PopupAppearance.IconSize * (sourceWindow?.DpiScale ?? 1)))).CenterVertical());
            line.Add(label);
            var button = TrackButtons.Action(line, () => { }, TrackButtons.Text, PopupAppearance.RowHeight).Padding(12, 0);
            line.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.SetBinding(UIElement.IsEnabledProperty, item, MenuItem.IsEnabledProperty);
            if (item.SubMenu != null)
                button.Click += () => OpenSubmenu(item, button);
            else if (item.Command is { } command)
            {
                button.Commands.Register(command, _ => InvokeAsync(command),
                    _ => item.IsEnabled && (item.CanClick?.Invoke() ?? true) && sourceWindow?.CommandRouter.CanExecute(command, commandTarget) == true);
                button.Command = command;
            }
            else button.Click += () => Close();
            buttons.Add(button); rows.Add(button);
        }
    }

    private bool IsAvailable(MenuEntry entry) => entry is not MenuItem item ||
        item.IsEnabled && (item.CanClick?.Invoke() ?? true) &&
        (item.Command == null || sourceWindow!.CommandRouter.CanExecute(item.Command, commandTarget));

    private async ValueTask InvokeAsync(Command command)
    {
        var window = sourceWindow; var target = commandTarget; var owner = PlacementTarget;
        var root = this; while (root.parent != null) root = root.parent;
        // A dialog begins its own transition on this input. Retire the old
        // glass menu before that transition captures the underlying page.
        if (command != ConfirmationCommand) root.Close(immediate: dialogCommands?.Contains(command) == true);
        if (window != null) await window.CommandRouter.ExecuteAsync(command, target, owner);
    }
    internal void ShowConfirmation(string title, string detail, string confirmLabel, Action confirm)
    {
        if (!IsOpen || confirmationButtons != null) return;
        var cancel = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.cancel")), () =>
        {
            confirmationButtons = null;
            SwitchContent(rows!);
            (buttons.FirstOrDefault(b => b.Command == ConfirmationCommand) ?? buttons[0]).Focus();
        }, TrackButtons.Text, PopupAppearance.RowHeight);
        var submit = TrackButtons.Action(new TextBlock().Text(confirmLabel), () =>
        {
            if (!IsOpen || confirmationButtons == null) return;
            Close();
            confirm();
        }, TrackButtons.Glass, PopupAppearance.RowHeight);
        confirmationButtons = [cancel, submit];
        var prompt = new StackPanel().Vertical().Spacing(10).Width(280).Padding(10).Children(
            new TextBlock().Text(title).FontSize(15).SemiBold().TextAlignment(TextAlignment.Center),
            new TextBlock().Text(detail).FontSize(13).Foreground(TextAppearance.Secondary)
                .TextWrapping(TextWrapping.Wrap).TextAlignment(TextAlignment.Center),
            new StackPanel().Horizontal().Spacing(4).CenterHorizontal().Children(cancel, submit));
        SwitchContent(prompt);
        cancel.Focus();
    }

    private void SwitchContent(FrameworkElement content)
    {
        pageMotion ??= new AnimationClock(TimeSpan.FromMilliseconds(230), Easing.CubicBezier(.2, 0, 0, 1));
        pageMotion.Stop();
        var from = Card.Bounds.Size;
        Card.Width = Card.Height = double.NaN;
        // During the morph the card deliberately clips the incoming page.
        // Only a settled page that actually exceeds the viewport should scroll.
        scroller!.HorizontalScroll = ScrollMode.Disabled;
        scroller.VerticalScroll = ScrollMode.Disabled;
        scroller.Content = content;
        scroller.SetScrollOffsets(0, 0);
        Card.Measure(sourceWindow!.ClientSize);
        var to = Card.DesiredSize;
        var reduced = DesktopMotion.PrefersReducedMotion();
        content.Opacity = 0;
        if (!reduced) { Card.Width = from.Width; Card.Height = from.Height; }
        pageMotion.TickCallback = t =>
        {
            if (!reduced)
            {
                Card.Width = from.Width + (to.Width - from.Width) * t;
                Card.Height = from.Height + (to.Height - from.Height) * t;
            }
            content.Opacity = Math.Min(1, t * 1.45);
        };
        pageMotion.CompletedCallback = () =>
        {
            Card.Width = Card.Height = double.NaN;
            scroller.VerticalScroll = ScrollMode.Auto;
            content.Opacity = 1;
        };
        pageMotion.Start();
    }
    private void OpenSubmenu(MenuItem item, Button owner)
    {
        if (item.SubMenu == null) return;
        child?.Close();
        child = new AnimatedContextMenu(MenuPlacement.Right, default, item.SubMenu) { parent = this };
        child.Show(owner);
    }
    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            Close(); PlacementTarget?.Focus(); e.Handled = true;
        }
        else if (!e.Handled && e.Key is Key.Up or Key.Down or Key.Home or Key.End)
        {
            var enabled = Buttons.Where(b => b.IsEffectivelyEnabled).ToArray();
            if (enabled.Length > 0)
            {
                var current = Array.FindIndex(enabled, b => b.IsFocused);
                var next = e.Key switch { Key.Home => 0, Key.End => enabled.Length - 1,
                    Key.Up => (current < 0 ? enabled.Length - 1 : (current + enabled.Length - 1) % enabled.Length), _ => (current + 1) % enabled.Length };
                enabled[next].Focus();
            }
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
    /// <inheritdoc/>
    protected override void OnDispose() { pageMotion?.Stop(); child?.Dispose(); Model.Dispose(); base.OnDispose(); }
}
