using System.Numerics;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ShellLayout
{
    internal ContentEdgeFade ContentTopFade { get; private set; } = null!;

    internal HeaderNavigation TopNavigation { get; private set; } = null!;
    private static string TopSearchPlaceholder => UiText.Get("search.input.placeholder");

    internal TextBox TopSearchInput { get; private set; } = null!;

    internal TransformDecorator TopNavigationMotion { get; private set; } = null!;
    internal readonly AnimationClock TopSearchMotion = new(TimeSpan.FromMilliseconds(320), Easing.Linear);
    private readonly List<(Page Page, HeaderButton Button)> navigationButtons = [];
    private Grid Layout()
    {
        Ui.ShellControls.StartupBackdrop = new Border().Background(ShellAppearance.Surface).Height(96).Top();

        Ui.ShellControls.StartupHeader = Header();
        Ui.ShellControls.StartupHeader.Opacity = 0;
        Ui.ShellControls.StartupHeader.IsHitTestVisible = false;

        Ui.ShellControls.StartupContent = BuildPages();
        VisualTree.Visit(Ui.ShellControls.StartupContent, element =>
        {
            if (element is ScrollViewer viewer) viewer.CornerRadius = 0;
            if (element is ScrollableItemsBase items) items.CornerRadius = 0;
        });
        Ui.ShellControls.StartupContent.Opacity = 0;
        Ui.ShellControls.StartupContent.IsHitTestVisible = false;
        Ui.ShellControls.ContentFrame = new Border()
            .Padding(36, ShellHeader.HeaderHeight + 30, 36, 0).Child(Ui.ShellControls.StartupContent);
        Ui.ShellControls.ShellScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).CornerRadius(0);
        Ui.ShellControls.ShellScroll.ScrollChanged += Ui.Collection.ObserveLibraryPointerMotion;
        Ui.ShellControls.ShellPageScroll = new ShellPageScroll(Ui.ShellControls.ContentFrame, Ui.ShellControls.ShellScroll, Ui.Pages.PageContentScroll, ScrollShellWheel,
            () => Ui.Navigation.CurrentPage.Value != Page.Chats ? ContentEdgeFade.BottomHeight : 0,
            () => Ui.Navigation.CurrentPage.Value == Page.Chats ? double.PositiveInfinity : 1440,
            () => Ui.Navigation.CurrentPage.Value == Page.Track,
            () => Ui.Navigation.CurrentPage.Value == Page.Studio ? Ui.Pages.Studio.DraftScroll : null);
        Ui.ShellControls.ShellScroll.Content = Ui.ShellControls.ShellPageScroll;
        Ui.Navigation.CurrentPage.Changed += () =>
        {
            Ui.Track.Details.EndTrackResizeCoalescing();
            Ui.ShellControls.StartupHeader.InvalidateBackdrop();
            UpdatePageInsets();
            Ui.Library.UpdateLibraryCardSize(Ui.Runtime.Window?.ClientSize.Width ?? Ui.ShellControls.ContentSurface.ActualWidth);
            Ui.Library.RefreshPendingOverview();
        };
        ContentTopFade = new ContentEdgeFade(ShellAppearance.Surface, fromTop: true) { Strength = .85 };
        ContentTopFade.Height(ShellHeader.HeaderHeight + 32).Top().IsHitTestVisible(false);
        // The header's backdrop samples this layer on both the live and replay paths.
        // The window already clears to Surface. On X11 an extra opaque fill
        // here shades the entire viewport again on every wheel frame.
        Ui.ShellControls.ContentSurface = new Border().Background(OperatingSystem.IsLinux() ? Color.Transparent : ShellAppearance.Surface).Child(
            new Grid().Columns("*").Rows("*").Children(Ui.ShellControls.ShellScroll, ContentTopFade));
        Ui.ShellControls.ContentBottomFade = new ContentEdgeFade(ShellAppearance.Surface).Height(ContentEdgeFade.BottomHeight).Bottom().IsHitTestVisible(false);
        Ui.ShellControls.ContentBottomFade.Transitions = [Transition.Create(ContentEdgeFade.StrengthProperty, 220, Easing.CubicBezier(.2, 0, 0, 1))];
        Ui.ShellControls.ContentBottomFade.Bind(ContentEdgeFade.StrengthProperty, Ui.PlayerControls.PlayerVisible, visible => visible ? ContentEdgeFade.PlayerOpacity : 1d);
        // Use the arranged viewport as well as native resize notifications. Some platforms
        // apply programmatic window sizes without delivering ClientSizeChanged first.
        Ui.ShellControls.ContentSurface.SizeChanged += e =>
        {
            Ui.Library.UpdateLibraryCardSize(e.NewSize.Width);
        };

        var playerBar = Ui.Player.PlayerBar();
        Ui.ShellControls.PlayerChrome.SizeChanged += e => Ui.PlayerControls.Backdrop.Height = e.NewSize.Height;
        Ui.PlayerControls.PlayerVisible.Changed += () =>
        {
            if (Ui.PlayerControls.PlayerVisible.Value) return;
            Ui.Queue.QueueOpen.Value = false;
            foreach (var menu in Ui.ShellControls.Menus.Entries)
                if (ReferenceEquals(menu.State, Ui.Queue.QueueOpen)) menu.Layer.Close(true);
            Ui.PlayerControls.Backdrop.Height = 0;
        };
        Ui.Identity.Workspace = new PlayerWorkspace(Ui.ShellControls.ContentSurface);
        Ui.Identity.Workspace.Columns("*").Rows("64,*,Auto").Children(
            Ui.PlayerControls.Backdrop.Row(1).RowSpan(2),
            Ui.ShellControls.ContentSurface.Row(0).RowSpan(2),
            Ui.ShellControls.ContentBottomFade.Row(0).RowSpan(2),
            new ShellHeader.BackdropLayer(Ui.ShellControls.StartupHeader).Row(0),
            Ui.Identity.Workspace.PageImage.Row(0).RowSpan(2),
            playerBar.Row(2),
            Ui.Queue.QueuePanel().Row(0).RowSpan(3),
            ProfilePanel().Row(0).RowSpan(3));
        Ui.Identity.Workspace.IsVisible = false;
        Ui.Identity.Workspace.IsEnabled = false;
        Ui.Identity.Workspace.IsHitTestVisible = false;

        // Keep the backdrop and splash in a single-cell root so they always cover
        // the client area from the very first layout pass.
        return new PresentationRoot().Columns("*").Rows("*").Children(
            Ui.ShellControls.StartupBackdrop.Row(0),
            Ui.Identity.Workspace.Row(0),
            Ui.Account.LoginScreen().Row(0),
            Ui.Splash.StartupSplash().Row(0),
            Ui.Player.ExpandedPlayer().Row(0),
            Ui.Dialogs.PlaylistPickerView().Row(0),
            Ui.DialogsView.Editor.CreateView().Row(0),
            Ui.Pages.Studio.TrackEditor.Dialog.Row(0),
            Ui.DialogsView.ShareDialog.CreateView().Row(0),
            Ui.GetChatPage().Composer.BuildAttachMenu().Row(0),
            Ui.GetChatPage().Overlays.Menu.CreateView().Row(0),
            Ui.GetChatPage().Emoji.Build().Row(0),
            Ui.GetChatPage().Music.BuildPicker().Row(0),
            Ui.SettingsView.ShortcutRecorderView().Row(0),
            Ui.GetChatPage().Viewer.CreateView().Row(0),
            Ui.Account.EmbeddedLoginPanel().Row(0),
            Ui.Splash.WidevineSetupView().Row(0));
    }

    internal bool ScrollShellWheel(MouseWheelEventArgs args)
    {
        var (immediate, released) = Ui.Track.Details.BeginWheel();
        bool moved;
        if (Ui.Navigation.SmoothScrolls.TryGetValue(Ui.ShellControls.ShellScroll, out var motion))
            moved = motion.ScrollWheel(args.Delta.Y, startImmediately: immediate);
        else
        {
            var before = Ui.ShellControls.ShellScroll.VerticalOffset;
            Ui.ShellControls.ShellScroll.SetScrollOffsets(0, before - args.Delta.Y * ThemeManager.DefaultMetrics.ScrollWheelStep);
            moved = Math.Abs(Ui.ShellControls.ShellScroll.VerticalOffset - before) > .01;
        }
        Ui.Track.Details.EndWheel(moved, immediate, released);
        return moved;
    }

    private ShellHeader Header()
    {
        var searchTrigger = Nav("magnifying-glass", UiText.Get("header.search"), Page.Search, OpenTopSearch);
        Ui.SettingsView.ShortcutHint(searchTrigger, ShortcutAction.Search);
        TopNavigation = new HeaderNavigation();
        TopNavigation.Horizontal().Spacing(8)
            .Height(ShellHeader.NavigationButtonHeight).ClipToBounds().Children(
                Nav("house-simple", UiText.Get("header.home"), Page.Home), Nav("broadcast", UiText.Get("header.feed"), Page.Feed),
                Nav("books", UiText.Get("header.library"), Page.Library),
                Nav("waveform", UiText.Get("header.studio"), Page.Studio), searchTrigger);
        RefreshNavVisuals();
        TopNavigationMotion = new TransformDecorator { Child = TopNavigation };
        TopSearchInput = new TextBox().BindText(Ui.SearchState.Query).Placeholder(TopSearchPlaceholder)
            .Background(Color.Transparent).BorderThickness(0).FontSize(13).Focusable(false)
            .OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; Ui.Runtime.Run(Ui.Search.SearchAsync); CloseTopSearch(clear: false); } })
            .OnLostFocus(() => { if (Ui.ShellControls.Searching.Value) CloseTopSearch(clear: true); });
        TopSearchInput.IsTabStop = false;
        Ui.ShellControls.TopSearchBar = new HeaderSearchField(TopSearchInput, shellTrigger: searchTrigger)
            .IsHitTestVisible(false);
        Ui.SearchState.Query.Changed += Ui.Search.RefreshSearchLinkPreview;

        ProfileButton = new HeaderButton(new CornerRadius(ShellHeader.AccountButtonSize / 2)).Content(new Grid().Columns("*").Rows("*").Width(30).Height(30).Children(
                new Border().Background(Color.FromRgb(65, 65, 65)).CornerRadius(15).ClipToBounds().BindIsVisible(Ui.Identity.SignedIn)
                    .Child(new Grid().Columns("*").Rows("*").Children(
                        new TextBlock().BindText(Ui.Artwork.ProfileInitial).FontSize(12).Bold().CenterHorizontal().CenterVertical().BindIsVisible(Ui.Artwork.HasAvatar, value => !value),
                        Ui.Artwork.ProfileAvatar.BindIsVisible(Ui.Artwork.HasAvatar))),
                Icons.View("user-circle", 24).CenterHorizontal().CenterVertical().BindIsVisible(Ui.Identity.SignedIn, value => !value)))
            .Padding(2).Width(ShellHeader.AccountButtonSize).Height(ShellHeader.AccountButtonSize).CornerRadius(ShellHeader.AccountButtonSize / 2)
            .OnClick(() => { Ui.ShellControls.ProfileOpen.Value = !Ui.ShellControls.ProfileOpen.Value; Ui.Queue.QueueOpen.Value = false; }).CenterVertical();
        var settingsGlyph = Icons.TintableView("gear", 24, out var settingsInk);
        var settings = new HeaderButton(new CornerRadius(ShellHeader.AccountButtonSize / 2))
            .Width(ShellHeader.AccountButtonSize).Height(ShellHeader.AccountButtonSize).CenterVertical();
        var settingsIcon = settings.WithActivationMotion(settingsGlyph, progress => Matrix3x2.CreateRotation(progress * MathF.PI / 2));
        settings.Content(settingsIcon.Center()).OnClick(() => Ui.Runtime.Run(() => Ui.SettingsView.ShowSettingsAsync(Ui.SettingsView.SelectedSection.Value)));
        settings.UseAnimatedInk(settingsInk, ShellAppearance.Surface.Lerp(ShellAppearance.NavInk, .85), ShellAppearance.NavInk, ShellAppearance.NavInk);
        SettingsButton = Ui.SettingsView.ShortcutHint(settings, ShortcutAction.Settings);
        Ui.Navigation.CurrentPage.Changed += () => settings.SetSelected(Ui.Navigation.CurrentPage.Value == Page.Settings);

        return new ShellHeader(() => Ui.ShellControls.ContentSurface,
            new StackPanel().Horizontal().Spacing(12).CenterVertical().Children(
                Icons.LogoView(26, 25).CenterVertical(),
                Ui.Pages.NavigationPill()),
            new ShellHeader.NavigationContent(TopNavigationMotion, Ui.ShellControls.TopSearchBar).CenterVertical().ClipToBounds(),
            new StackPanel().Horizontal().Spacing(5).CenterVertical().Children(Ui.GetChatPage().Inbox.BuildHeader(), SettingsButton, ProfileButton),
            () => OperatingSystem.IsWindows() && Ui.Navigation.CurrentPage.Value == Page.Track,
            // Sample changed content on the frame that moves it. An independent
            // 16 ms timer alternated cheap and expensive frames on fast displays.
            () => OperatingSystem.IsWindows() || !Ui.Track.TrackScrollInMotion() && (Ui.PlayerControls.Expanded.Animation.IsRunning || Ui.ShellControls.ContentSurface.CacheMode is BitmapCache)
                ? WindowPresentation.SubtreeContentVersion(Ui.ShellControls.ContentSurface) : null);
    }

    internal void UpdatePageInsets()
    {
        var inset = Ui.Navigation.CurrentPage.Value == Page.Chats ? 16 : 36;
        // The shell collapses this gap before the inner list starts scrolling.
        // At 125% 94 DIPs is 117.5 pixels. Round once, independently of the
        // moving origin, so successive layouts cannot alternate by one pixel.
        double top = ShellHeader.HeaderHeight + 30;
        if (OperatingSystem.IsWindows() && Ui.Runtime.Window != null) top = LayoutRounding.RoundToPixel(top, Ui.Runtime.Window.DpiScale);
        Ui.ShellControls.ContentFrame.Padding = new Thickness(inset, top, inset, 0);
    }

    private HeaderButton Nav(string icon, string label, Page target, Action? action = null)
    {
        var glyph = Icons.TintableView(icon, 18, out var ink);
        var text = new TextBlock().Text(label).FontSize(11).SemiBold().CenterVertical();
        var button = new HeaderButton(new CornerRadius(ShellHeader.NavigationButtonHeight / 2), sharedSelection: true).Padding(11, 0).Height(ShellHeader.NavigationButtonHeight)
            .BindIsEnabled(Ui.Navigation.CurrentPage, value => action != null || value != target);
        Func<float, Matrix3x2>? activation = target switch
        {
            Page.Home => progress => Matrix3x2.CreateTranslation(0, -3.2f * MathF.Sin(MathF.PI * progress)),
            Page.Studio => progress => Matrix3x2.CreateScale(1, 1 + .32f * MathF.Sin(2 * MathF.PI * progress) * (1 - progress)),
            Page.Feed => progress => Matrix3x2.CreateScale(1 + .18f * MathF.Sin(MathF.PI * progress)),
            Page.Library => progress => Matrix3x2.CreateRotation(-.24f * MathF.Sin(2 * MathF.PI * progress) * (1 - progress)),
            Page.Chats => progress =>
            {
                var bounce = MathF.Sin(2 * MathF.PI * progress) * (1 - progress);
                return Matrix3x2.CreateScale(1 + .14f * bounce, 1 - .14f * bounce) * Matrix3x2.CreateTranslation(0, 2.6f * bounce);
            },
            _ => null
        };
        // The damped motions already ease each swing. Give both phases time to read.
        var damped = target is Page.Library or Page.Studio or Page.Chats;
        FrameworkElement iconView = activation == null ? glyph : button.WithActivationMotion(glyph, activation,
            durationMs: damped ? 440 : 300, easing: damped ? Easing.Linear : null);
        button.Content(new StackPanel().Horizontal().Spacing(6).CenterVertical().Children(iconView.CenterVertical(), text));
        button.UseAnimatedInk(ink, ShellAppearance.NavInk, Color.White, Color.White, (text, ShellAppearance.NavText, Color.White));
        navigationButtons.Add((target, button));
        return button.OnClick(action ?? (() => { if (Ui.Navigation.CurrentPage.Value != target) Ui.Runtime.Run(() => Ui.Navigation.PageCoordinator.OpenAsync(target)); }));
    }

    internal void RefreshNavVisuals()
    {
        var page = Ui.Navigation.CurrentPage.Value;
        var section = LibraryItemRules.IsLibrary(page) ? Page.Library : page;
        HeaderButton? selected = null;
        foreach (var (target, button) in navigationButtons)
        {
            button.SetSelected(target == section);
            if (target == section) selected = button;
        }
        TopNavigation.Select(selected);
    }

    internal void OpenTopSearch()
    {
        if (Ui.ShellControls.Searching.Value) return;
        Ui.SearchState.Query.Value = "";
        Ui.ShellControls.Searching.Value = true;
        SetTopNavigationInput(false);
        Ui.ShellControls.TopSearchBar.IsHitTestVisible = true;
        TopSearchInput.Placeholder = TopSearchPlaceholder;
        TopSearchInput.Focusable = true;
        TopSearchInput.IsTabStop = true;
        TopSearchInput.Focus();
        AnimateTopSearch(1);
    }

    internal void CloseTopSearch(bool clear)
    {
        if (!Ui.ShellControls.Searching.Value) return;
        Ui.ShellControls.Searching.Value = false;
        Ui.ShellControls.TopSearchBar.IsHitTestVisible = false;
        TopSearchInput.Placeholder = "";
        TopSearchInput.IsTabStop = false;
        if (TopSearchInput.IsFocused) Ui.Runtime.Window.FocusManager.ClearFocus();
        TopSearchInput.Focusable = false;
        if (clear) Ui.SearchState.Query.Value = "";
        AnimateTopSearch(0);
    }

    private void AnimateTopSearch(double target)
    {
        TopSearchMotion.Stop();
        var from = Ui.ShellControls.TopSearchBar.Reveal;
        TopSearchMotion.Duration = TimeSpan.FromMilliseconds(Math.Max(1, Math.Abs(target - from) * (target == 1 ? 320 : 250)));
        TopSearchMotion.TickCallback = progress => PaintTopSearch(from + (target - from) * progress);
        TopSearchMotion.CompletedCallback = Finish;
        PaintTopSearch(from);
        if (from != target) TopSearchMotion.Start();
        else Finish();

        void Finish()
        {
            PaintTopSearch(target);
            if (target == 0) SetTopNavigationInput(true);
        }
    }

    private void PaintTopSearch(double reveal)
    {
        var exit = HeaderSearchField.SearchPhase(reveal, 0, .46);
        TopNavigationMotion.Transform = Matrix3x2.CreateTranslation(0, (float)(-24 * exit));
        TopNavigation.Opacity = 1 - exit;
        Ui.ShellControls.TopSearchBar.SetReveal(reveal, reveal > 0 || Ui.ShellControls.Searching.Value);
    }

    private void SetTopNavigationInput(bool enabled)
    {
        TopNavigation.IsHitTestVisible = enabled;
        foreach (var button in TopNavigation.Children.OfType<Button>())
            button.IsTabStop = button.Focusable = enabled;
    }

    private DockPanel BuildPages()
    {
        var listBody = new Grid().Columns("*").Rows("*").Children(
            Ui.Home.HomePageView().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Home),
            Ui.Pages.CreateHomeLoadingView().IsVisible(false),
            Ui.Feed.FeedPageView().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Feed),
            Ui.Pages.Studio.Build(Ui.Library).BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Studio),
            Ui.Search.SearchPage().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Search),
            Ui.GetChatPage().Build().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Chats),
            Ui.Track.Details.Build().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Track),
            Ui.Profiles.UserProfilePageView().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.UserProfile),
            Ui.Library.LibraryOverview().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Library),
            Ui.Likes.LikedTracksPage().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.LibraryTracks),
            Ui.Library.CollectionPage().BindIsVisible(Ui.Navigation.CurrentPage, NavigationRoute.IsCollectionPage),
            Ui.SettingsView.SettingsPageView().BindIsVisible(Ui.Navigation.CurrentPage, value => value == Page.Settings));
        return new DockPanel().LastChildFill().Spacing(18).Children(
            Ui.Likes.LibraryTabs().DockTop(),
            listBody);
    }

    private FloatingMenuLayer ProfilePanel() => Ui.ShellControls.Menus.Create(ProfileButton, Ui.ShellControls.StartupHeader.AccountCard,
        FloatingMenuLayer.CreateCard(new StackPanel().Vertical().Spacing(6).Children(
            new Grid().Columns("Auto,*").Rows("Auto").Spacing(12).Margin(12, 10, 12, 12).Children(
                new Border().Width(44).Height(44).CornerRadius(22).ClipToBounds().CenterVertical().BindIsVisible(Ui.Identity.SignedIn)
                    .Background(Color.FromRgb(65, 65, 65)).Child(new Grid().Columns("*").Rows("*").Children(
                        new TextBlock().BindText(Ui.Artwork.ProfileInitial).FontSize(16).SemiBold().Center().BindIsVisible(Ui.Artwork.HasAvatar, value => !value),
                        Ui.Artwork.ProfileMenuAvatar.BindIsVisible(Ui.Artwork.HasAvatar))),
                new StackPanel().Vertical().Spacing(5).CenterVertical().Column(1).Children(
                    new TextBlock().BindText(Ui.Identity.ProfileName).TextTrimming(TextTrimming.CharacterEllipsis).SemiBold().FontSize(14),
                    new TextBlock().BindText(Ui.Identity.SignedIn, value => value ? UiText.Get("account.soundcloud") : UiText.Get("auth.prompt.libraryFeed"))
                        .Foreground(ShellAppearance.Muted).FontSize(12).TextWrapping(TextWrapping.Wrap))),
            ShellMenus.Choice("user-circle", UiText.Get("profile.myProfile"), () => { Ui.ShellControls.ProfileOpen.Value = false; if (Ui.Identity.User != null) Ui.Runtime.Run(() => Ui.Profiles.OpenUserProfileAsync(Ui.Identity.User)); }).BindIsVisible(Ui.Identity.SignedIn),
            ShellMenus.Choice("user-circle", UiText.Get("auth.signIn"), () => { Ui.ShellControls.ProfileOpen.Value = false; Ui.Runtime.Run(Ui.Account.LoginAsync); }).BindIsVisible(Ui.Identity.SignedIn, value => !value),
            ShellMenus.Choice("sign-out", UiText.Get("account.signOut.action"), () => { Ui.ShellControls.ProfileOpen.Value = false; Ui.Runtime.Run(Ui.Account.LogoutAsync); }).BindIsVisible(Ui.Identity.SignedIn)), 300),
        Ui.ShellControls.ProfileOpen, FloatingMenuPlacement.BelowRight);

    internal void OpenIllustrationCredits() =>
        OpenExternalUrl("https://icons8.com", () => Ui.Navigation.Status.Value = UiText.Get("settings.about.iconsSiteFailed"));
}
