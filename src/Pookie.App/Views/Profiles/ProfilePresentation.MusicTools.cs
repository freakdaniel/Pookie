using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    private FrameworkElement sectionBar = null!, musicSearch = null!;
    internal Button TrackOrderButton { get; private set; } = null!;
    private TextBlock trackOrderLabel = null!;
    internal TextBox MusicFilter { get; private set; } = null!;
    private SearchActivityGlyph musicActivity = null!;
    private DebouncedAction musicDebounce = null!;
    private ProfileMusicView? boundMusic;
    private bool restoringFilter;

    private static string SectionHeading(UserSection section, string name) => section switch
    {
        UserSection.Tracks => UiText.Get("profile.heading.tracks"),
        UserSection.Albums => UiText.Get("profile.heading.albums"),
        UserSection.Playlists => UiText.Get("profile.heading.playlists"),
        UserSection.Reposts => UiText.Format("profile.heading.reposts", name),
        UserSection.Likes => UiText.Get("profile.heading.likes"),
        UserSection.Comments => UiText.Get("profile.heading.comments"),
        UserSection.Followers => UiText.Get("profile.heading.followers"),
        UserSection.Following => UiText.Format("profile.heading.following", name),
        UserSection.About => UiText.Get("profile.heading.about"),
        _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    private static string OrderLabel(ProfileTrackOrder order) => order switch
    {
        ProfileTrackOrder.Popular => UiText.Get("profile.sort.popular"),
        ProfileTrackOrder.Oldest => UiText.Get("comments.sort.oldest"),
        _ => UiText.Get("comments.sort.newest")
    };

    private FrameworkElement CreateSectionBar()
    {
        UserSectionHeading = new TextBlock().FontSize(22).Bold().TextTrimming(TextTrimming.CharacterEllipsis).CenterVertical();
        musicActivity = new SearchActivityGlyph(TrackButtons.OnSurface);
        musicDebounce = new(() =>
        {
            if (boundMusic == null) return;
            boundMusic.Filter = MusicFilter.Text;
            RefreshMusicResults();
        });
        MusicFilter = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder")).OnTextChanged(value =>
        {
            if (restoringFilter || boundMusic == null) return;
            musicActivity.SetLoading(true);
            musicDebounce.Schedule(string.IsNullOrWhiteSpace(value));
        });
        MusicFilter.OnKeyDown(e =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            musicDebounce.Flush();
        });
        musicSearch = MaterialSearchField.CreateGlass(MusicFilter, liveGlass: true, activity: musicActivity).Width(320);
        trackOrderLabel = new TextBlock().FontSize(13).SemiBold().CenterVertical();
        TrackOrderButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(
            Icons.View("funnel", 17, TrackButtons.OnSurface).CenterVertical(), trackOrderLabel,
            Icons.View("caret-down", 14, ShellAppearance.Muted).CenterVertical()), () => { }, TrackButtons.Text, 36)
            .Padding(12, 0).CenterVertical();
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        foreach (var order in Enum.GetValues<ProfileTrackOrder>())
        {
            var icon = order switch
            {
                ProfileTrackOrder.Popular => "play-solid",
                ProfileTrackOrder.Oldest => "clock",
                _ => "clock-counter-clockwise"
            };
            var command = PopupAppearance.MenuCommand("pookie.profile.sort." + order, OrderLabel(order), icon);
            TrackOrderButton.Commands.Register(command, () =>
            {
                if (SelectedSection.Value != UserSection.Tracks || boundMusic == null) return;
                boundMusic.Order = order;
                musicDebounce.Flush();
            });
            menu.Item(command);
        }
        PopupAppearance.Attach(TrackOrderButton, menu);
        TrackOrderButton.OnClick(() => menu.Toggle(TrackOrderButton));
        return new Grid().Columns("*,Auto,Auto").Rows("Auto").Spacing(12).Padding(8, 0).Children(
            UserSectionHeading.Column(0), TrackOrderButton.Column(1), musicSearch.Column(2));
    }

    private void RefreshMusicResults()
    {
        if (Ui.Navigation.CurrentPage.Value != Page.UserProfile || boundMusic == null ||
            boundMusic != CachedProfile?.Music(SelectedSection.Value)) return;
        UserProfileScroll?.SetScrollOffsets(0, 0);
        RenderUserProfile();
        CheckUserProfileEnd();
    }

    private void RenderSectionBar(UserSection section, string name, bool loading)
    {
        sectionBar.IsVisible = section != UserSection.Overview;
        if (sectionBar.IsVisible) UserSectionHeading.Text = SectionHeading(section, name);
        var view = CachedProfile!.Music(section);
        if (boundMusic != view)
        {
            restoringFilter = true;
            try { MusicFilter.Text = view?.Filter ?? ""; }
            finally { restoringFilter = false; }
            boundMusic = view;
        }
        musicSearch.IsVisible = view != null;
        TrackOrderButton.IsVisible = section == UserSection.Tracks;
        if (TrackOrderButton.IsVisible) trackOrderLabel.Text = OrderLabel(view!.Order);
        musicActivity.SetLoading(view != null && (musicDebounce.Pending || loading));
    }
}
