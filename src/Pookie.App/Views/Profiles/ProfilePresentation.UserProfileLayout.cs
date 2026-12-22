using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal Image UserAvatar { get; private set; } = null!;
    internal Image UserBanner { get; private set; } = null!;

    internal TextBlock UserName { get; private set; } = null!;
    internal TextBlock UserFullName { get; private set; } = null!;
    internal TextBlock UserNotice { get; private set; } = null!;
    internal TextBlock UserSectionHeading { get; private set; } = null!;

    internal TextBlock UserFollowerCount { get; private set; } = null!;
    internal TextBlock UserFollowingCount { get; private set; } = null!;
    internal TextBlock UserTrackCount { get; private set; } = null!;

    internal Button UserRetry { get; private set; } = null!;
    internal Button UserCopy { get; private set; } = null!;
    internal Button UserOpen { get; private set; } = null!;

    internal FrameworkElement UserHero { get; private set; } = null!;
    internal FrameworkElement UserOverview { get; private set; } = null!;
    internal FrameworkElement UserAbout { get; private set; } = null!;
    internal FrameworkElement UserTabs { get; private set; } = null!;

    internal FrameworkElement UserVerified { get; private set; } = null!;
    internal FrameworkElement UserArtistPro { get; private set; } = null!;

    internal Border UserCountryFlag { get; private set; } = null!;

    internal Image UserCountryFlagImage { get; private set; } = null!;

    internal Grid UserCounters { get; private set; } = null!;

    internal Button UserTracksCounter { get; private set; } = null!;
    internal Button UserBioMore { get; private set; } = null!;

    internal TextBlock UserBioHeading { get; private set; } = null!;

    internal ItemsControl UserTrackList { get; private set; } = null!;
    internal ItemsControl UserCardGrid { get; private set; } = null!;

    internal ScrollViewer UserOverviewScroll { get; private set; } = null!;
    internal ScrollViewer UserAboutScroll { get; private set; } = null!;

    internal StackPanel UserOverviewBody { get; private set; } = null!;
    internal StackPanel UserAboutLinks { get; private set; } = null!;
    internal StackPanel UserSidebarLinks { get; private set; } = null!;

    internal DescriptionTextBlock UserDescription { get; private set; } = null!;

    internal DescriptionLinks UserDescriptionLinks { get; private set; } = null!;

    internal LibraryLoadingView UserOverviewLoading { get; private set; } = null!;
    internal LibraryLoadingView UserSectionLoading { get; private set; } = null!;

    internal LibraryLoadingView UserLikesLoading { get; private set; } = null!;
    internal LibraryLoadingView UserFollowersLoading { get; private set; } = null!;
    internal LibraryLoadingView UserFollowingLoading { get; private set; } = null!;
    internal LibraryLoadingView UserCommentsLoading { get; private set; } = null!;

    internal UserProfileHeader UserHeader { get; private set; } = null!;
    private TextBlock userEmpty = null!, userAboutDetails = null!;
    internal readonly List<CompactTrackRow> UserPreviewRows = [];
    internal readonly List<LikedTrackRow> UserPublicationRows = [];
    internal readonly List<(LibraryItem Item, FrameworkElement Root)> UserPublications = [];
    private StackPanel userSidebarLikes = null!, userSidebarFollowing = null!;

    internal AvatarGroup UserSidebarFollowers { get; private set; } = null!;

    internal FrameworkElement UserLikesSection { get; private set; } = null!;
    internal FrameworkElement UserFollowersSection { get; private set; } = null!;
    internal FrameworkElement UserFollowingSection { get; private set; } = null!;
    internal FrameworkElement UserSidebarAboutSection { get; private set; } = null!;

    private LibraryItem[]? renderedUserLikes, renderedUserFollowers, renderedUserFollowing;
    internal readonly List<CompactTrackRow> UserSidebarRows = [];

    internal DescriptionLinks UserBioLinks { get; private set; } = null!;
    private long renderedUserId;

    internal (long Id, string? Avatar, string? Banner) UserArtworkKey;

    private UserWebProfile[]? renderedUserLinks;
    internal bool UserArtworkReady;

    private long userArtworkGeneration;

    internal FrameworkElement UserProfilePageView()
    {
        UserAvatar = new Image().StretchMode(Stretch.UniformToFill);
        UserAvatar.Transitions = [Transition.Create(UIElement.OpacityProperty, 240)];
        UserBanner = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
        var avatar = new Border().Width(144).Height(144).CornerRadius(72).ClipToBounds().Child(Ui.Artwork.Covers.ArtworkLayer(UserAvatar));
        UserName = new TextBlock().FontSize(34).Bold().TextTrimming(TextTrimming.CharacterEllipsis);
        UserVerified = new Grid().Columns("*").Rows("*").Width(28).Height(28).Children(
            Icons.View("seal-fill", 28, Color.FromRgb(111, 183, 255)).Center(),
            Icons.View("check", 13, Color.FromRgb(15, 39, 64)).Center()).Hint(UiText.Get("profile.verified"));
        UserCountryFlagImage = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.StretchMode(Stretch.UniformToFill);
        UserCountryFlag = new Border().Width(24).Height(18).CornerRadius(3).ClipToBounds()
            .BorderBrush(Color.FromArgb(48, 255, 255, 255)).BorderThickness(.5).Child(UserCountryFlagImage);
        var proColor = Color.FromRgb(245, 205, 151);
        UserArtistPro = new Border().CornerRadius(8).Padding(8, 4).Left()
            .Background(Color.FromArgb(120, 59, 42, 22)).BorderBrush(Color.FromArgb(45, 255, 205, 143)).BorderThickness(1)
            .Child(new StackPanel().Horizontal().Spacing(5).Children(Icons.View("crown-simple-fill", 13, proColor).CenterVertical(),
                new TextBlock().Text("Artist Pro").FontSize(11).SemiBold().Foreground(proColor).CenterVertical()))
            .Hint(UiText.Get("profile.artistPro.subscription"));
        UserFullName = new TextBlock().FontSize(15).Foreground(TrackButtons.OnSurface).TextTrimming(TextTrimming.CharacterEllipsis);
        UserFollowerCount = new TextBlock(); UserFollowingCount = new TextBlock(); UserTrackCount = new TextBlock();
        Button Counter(TextBlock value, string title, UserSection section)
        {
            value.FontSize(17).Bold().TextTrimming(TextTrimming.CharacterEllipsis);
            var content = new StackPanel().Vertical().Spacing(5).Children(value,
                new TextBlock().Text(title).FontSize(10).Foreground(ShellAppearance.Muted));
            var button = TrackButtons.Action(content, () => Ui.Runtime.Run(() => OpenUserSectionAsync(section)), TrackButtons.Tonal, 74)
                .CornerRadius(12).Padding(10, 14);
            content.HorizontalAlignment = HorizontalAlignment.Stretch;
            ((MaterialTrackButton)button).Palette(ShellAppearance.Raised, TrackButtons.OnSurface);
            return button;
        }
        UserTracksCounter = Counter(UserTrackCount, UiText.Get("collection.trackLabel.many"), UserSection.Tracks).Column(2);
        UserCounters = new Grid().Columns("*,*,*").Rows("Auto").Spacing(8).Children(Counter(UserFollowerCount, UiText.Get("profile.stats.followers"), UserSection.Followers).Column(0),
            Counter(UserFollowingCount, UiText.Get("profile.stats.following"), UserSection.Following).Column(1), UserTracksCounter);
        var follow = Ui.Social.ArtistFollowButton(() => ProfileState?.User, TrackButtons.Glass, 42, withLabel: true);
        UserCopy = TrackButtons.Icon(Icons.View("copy", 20), () =>
        { if (ShareContent.TrackLink(ProfileState?.User.PermalinkUrl) is { } uri) Ui.Rows.CopyText(uri.AbsoluteUri); }, TrackButtons.Glass, 42);
        UserOpen = TrackButtons.Icon(Icons.View("arrow-square-out", 20), () =>
        { if (ProfileState?.User.PermalinkUrl is { } url) Ui.OpenExternalUrl(url, () => ShowUserProfileError(UiText.Get("profile.browser.openFailed"))); }, TrackButtons.Glass, 42);
        var actions = new StackPanel().Horizontal().Spacing(10).Children(follow, UserCopy, UserOpen);
        var identity = new StackPanel().Vertical().Spacing(7).Children(
            new UserIdentityLine(UserName.MaxWidth(600), UserVerified, UserCountryFlag).Initialize().Left(),
            UserArtistPro, UserFullName, actions.Margin(0, 10, 0, 0)).CenterVertical();
        var heroContent = new Grid().Columns("144,*").Rows("Auto").Spacing(24).Padding(28)
            .Children(avatar.Column(0).CenterVertical(), identity.Column(1));
        UserHeader = new UserProfileHeader(heroContent, UserBanner).Initialize();
        Ui.Artwork.UserHeaderGlass = new CoverGlassBackdrop(UserBanner, background: UserHeader.BackgroundLayer);
        UserHeader.BackgroundChanged += Ui.Artwork.UserHeaderGlass.Invalidate;
        foreach (var button in new[] { follow, UserCopy, UserOpen }.OfType<MaterialTrackButton>()) button.AttachGlassBackdrop(Ui.Artwork.UserHeaderGlass);
        UserHero = new CardShadow(new Border().Background(ShellAppearance.Raised).CornerRadius(20).ClipToBounds().Child(UserHeader))
            .Margin(-12, -8, -12, -12);
        UserTabs = new StackPanel().Horizontal().Spacing(22).Padding(8, 0).Children(
            new[] { UserSection.Overview, UserSection.Tracks, UserSection.Albums, UserSection.Playlists, UserSection.Reposts,
                UserSection.Likes, UserSection.Comments, UserSection.About }.Select(section => (Element)SectionTabs.Create(
                UserSectionTitle(section), SelectedSection, section, () => Ui.Runtime.Run(() => OpenUserSectionAsync(section)))).ToArray());
        UserSectionHeading = new TextBlock().FontSize(22).Bold();
        UserNotice = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap);
        UserRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13), RetryUserProfile, TrackButtons.Tonal, 32).Left();
        userEmpty = new TextBlock().FontSize(14).Foreground(ShellAppearance.Muted).Margin(8, 16).TextWrapping(TextWrapping.Wrap);
        UserTrackList = CreateUserTrackList(); UserCardGrid = Ui.Library.CreateCollectionGrid(false);
        userActivityEmpty = new TextBlock().Text(UiText.Get("feed.posts.empty")).FontSize(14).Foreground(ShellAppearance.Muted).IsVisible(false);
        UserOverviewBody = new StackPanel().Vertical().Children(UserPublicationListView(), userActivityEmpty);
        UserOverviewLoading = Ui.Library.CreateLibraryLoadingView(UserOverviewBody, preview: true);
        UserOverviewLoading.Skeleton.Preview = false;
        var activity = new StackPanel().Vertical().Spacing(36).Children(
            new TextBlock().Text(UiText.Get("profile.recentActivity")).FontSize(21).Bold(), UserOverviewLoading.Root);
        var biography = new DescriptionTextBlock { FontSize = 13, Foreground = ShellAppearance.Muted, MaxHeight = 180 };
        UserBioLinks = new(biography, uri => Ui.OpenExternalUrl(uri.AbsoluteUri, () => ShowUserProfileError(UiText.Get("links.openFailed"))))
        { LoadIcon = Ui.Runtime.Demo ? null : (uri, token) => (Ui.Artwork.DescriptionFavicons ??= new(Ui.Runtime.ImageDiskCache)).LoadAsync(uri, token) };
        UserSidebarBiography = biography;
        UserSidebarLinks = new StackPanel().Vertical().Spacing(6);
        userSidebarLikes = new StackPanel().Vertical().Spacing(6);
        UserSidebarFollowers = new AvatarGroup();
        userSidebarFollowing = new StackPanel().Vertical().Spacing(8);
        UserLikesLoading = Ui.Library.CreateLibraryLoadingView(userSidebarLikes, preview: true);
        UserFollowersLoading = Ui.Library.CreateLibraryLoadingView(UserSidebarFollowers, preview: true);
        UserFollowingLoading = Ui.Library.CreateLibraryLoadingView(userSidebarFollowing, preview: true);
        foreach (var view in new[] { UserLikesLoading, UserFollowersLoading, UserFollowingLoading }) view.Skeleton.Preview = false;
        UserFollowersLoading.Skeleton.AvatarStrip = true;
        UserLikesSection = UserSidebarSection(UiText.Get("library.likes"), UserLikesLoading.Root, UserSection.Likes);
        UserFollowersSection = UserSidebarSection(UiText.Get("profile.followers"), UserFollowersLoading.Root, UserSection.Followers);
        UserFollowingSection = UserSidebarSection(UiText.Get("library.following"), UserFollowingLoading.Root, UserSection.Following);
        UserBioHeading = new TextBlock().Text(UiText.Get("profile.about")).FontSize(18).Bold().IsVisible(false);
        UserBioMore = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.learnMore")).FontSize(12), () => Ui.Runtime.Run(() => OpenUserSectionAsync(UserSection.About)), TrackButtons.Text, 28).Padding(0).Left().IsVisible(false);
        biography.SizeChanged += _ => RefreshUserBiographyOverflow();
        UserSidebarAboutSection = new StackPanel().Vertical().Spacing(12).Children(UserBioHeading, biography, UserBioMore);
        UserSidebarComments = new StackPanel().Vertical().Spacing(18);
        UserCommentsLoading = Ui.Library.CreateLibraryLoadingView(UserSidebarComments, preview: true);
        UserCommentsLoading.Skeleton.Preview = false; UserCommentsLoading.Skeleton.TextOnly = true;
        userCommentsSection = UserSidebarSection(UiText.Get("track.comments.latest"), UserCommentsLoading.Root, UserSection.Comments);
        UserCommentsBody = new ViewportStackPanel { Viewport = () => UserCommentsScroll.Bounds }.Vertical().Spacing(24);
        UserCommentsScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(8, 0, 8, 0).Content(UserCommentsBody);
        var sidebar = new StackPanel().Vertical().Spacing(26).Children(UserCounters, UserSidebarAboutSection, UserSidebarLinks,
            UserLikesSection, UserFollowersSection, UserFollowingSection, userCommentsSection);
        if (OperatingSystem.IsLinux())
        {
            // Each section can move without repainting its artwork and text.
            // Keep the live navigation glass and the scrolling document outside
            // these caches. A late banner or avatar invalidates only its section.
            UserHero.CacheMode = new BitmapCache();
            UserTabs.CacheMode = new BitmapCache();
            foreach (var section in sidebar.Children.OfType<UIElement>())
                if (section != UserLikesSection) section.CacheMode = new BitmapCache();
        }
        UserOverview = new TrackPageColumns(activity, sidebar).Initialize();
        UserOverviewScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).Margin(-12, 0, -12, 0).Content(UserOverview);
        UserDescription = new DescriptionTextBlock { FontSize = 14, FontWeight = FontWeight.Normal, Foreground = ShellAppearance.Muted };
        UserDescriptionLinks = new(UserDescription, uri => Ui.OpenExternalUrl(uri.AbsoluteUri, () => ShowUserProfileError(UiText.Get("links.openFailed"))))
        { LoadIcon = Ui.Runtime.Demo ? null : (uri, token) => (Ui.Artwork.DescriptionFavicons ??= new(Ui.Runtime.ImageDiskCache)).LoadAsync(uri, token) };
        userAboutDetails = new TextBlock().FontSize(14).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap);
        UserAboutLinks = new StackPanel().Vertical().Spacing(10);
        UserAbout = new StackPanel().Vertical().Spacing(22).MaxWidth(900).Left().Children(userAboutDetails, UserDescription, UserAboutLinks);
        UserAboutScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(8, 0, 8, 0).Content(UserAbout);
        UserSectionLoading = Ui.Library.CreateLibraryLoadingView(new Grid().Columns("*").Rows("*").Children(UserCommentsScroll, UserTrackList, UserCardGrid));
        return new DockPanel().LastChildFill().Spacing(22).Children(UserHero.DockTop(), UserTabs.DockTop(),
            UserSectionHeading.DockTop(), new StackPanel().Vertical().Spacing(8).Children(UserNotice, UserRetry).DockTop(),
            new Grid().Columns("*").Rows("*").Children(UserOverviewScroll, UserAboutScroll, UserSectionLoading.Root, userEmpty.Top()));
    }

    internal DescriptionTextBlock UserSidebarBiography { get; private set; } = null!;

    private FrameworkElement UserSidebarSection(string title, FrameworkElement content, UserSection section) =>
        new StackPanel().Vertical().Spacing(12).Children(Ui.Library.SectionHeader(title, () => Ui.Runtime.Run(() => OpenUserSectionAsync(section))), content);

    private ItemsControl CreateUserTrackList()
    {
        var list = ShellAppearance.ViewportList().Items(Array.Empty<SoundCloudTrack>(), track => track.Title).ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride })
            .Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap));
        list.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = CreateUserTrackRow(pooled: true);
            context.Register("row", row.Root); return row.Root;
        }, (_, track, _, context) => Ui.Rows.BindLibraryTrackRow(Ui.RowState.LikedRows[context.Get<Grid>("row")], track),
        (_, _, _, context) => Ui.Rows.ClearLibraryTrackRow(Ui.RowState.LikedRows[context.Get<Grid>("row")]));
        return list;
    }
}
