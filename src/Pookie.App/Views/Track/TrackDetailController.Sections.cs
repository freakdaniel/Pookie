using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    internal readonly ObservableValue<TrackSection> Section = new(TrackSection.Overview);
    internal FrameworkElement Overview = null!, SectionContent = null!;
    private FrameworkElement trackDetailSectionTracks = null!;
    internal FrameworkElement SectionCards = null!;
    private TextBlock trackDetailSectionEmpty = null!;
    internal LibrarySkeleton SectionSkeleton = null!;
    internal readonly List<LikedTrackRow> SectionRows = [];
    private string? failedTrackSectionCursor;

    private FrameworkElement TrackDetailSectionsView() => new StackPanel().Horizontal().Spacing(24).Margin(24, 0).Children(
        Enum.GetValues<TrackSection>().Select(section => (Element)SectionTabs.Create(TrackSectionTitle(section), Section, section,
            () => app.Run(() => OpenTrackSectionAsync(section)))).ToArray());

    private FrameworkElement TrackDetailSectionContentView()
    {
        trackDetailSectionTracks = TrackSectionTracksView();
        SectionCards = TrackSectionCardsView();
        trackDetailSectionEmpty = new TextBlock().FontSize(14).Foreground(TextAppearance.Secondary).Margin(0, 12);
        SectionSkeleton = new LibrarySkeleton();
        return SectionContent = new StackPanel().Vertical().Spacing(16).Margin(24, 0, 24, 0)
            .Children(trackDetailSectionTracks, SectionCards, SectionSkeleton, trackDetailSectionEmpty).IsVisible(false);
    }

    private static string TrackSectionTitle(TrackSection section) => section switch
    {
        TrackSection.Overview => UiText.Get("library.overview"), TrackSection.Reposts => UiText.Get("profile.reposts.title"), TrackSection.Albums => UiText.Get("library.albums"),
        TrackSection.Playlists => UiText.Get("library.playlists"), _ => UiText.Get("track.related.heading")
    };
    private static string TrackSectionApi(TrackSection section) => section switch
    {
        TrackSection.Reposts => "reposts", TrackSection.Albums => "albums", TrackSection.Playlists => "playlists",
        TrackSection.Related => "related", _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    internal Task OpenTrackSectionAsync(TrackSection section)
    {
        if (State is not { } state || Section.Value == section) return Task.CompletedTask;
        return app.Pages.LoadAsync(app.Navigation.Current.Route with { Track = state.Track, TrackSection = section }, async generation =>
        {
            State = state with { SectionLoading = false, SectionError = "" };
            Section.Value = section; failedTrackSectionCursor = null;
            // Switching a subsection retains the hero's decoded artwork, backdrop,
            // waveform and playback position; only the body changes.
            RenderTrackDetailHeader(); Comments.Render(); RenderTrackDetailRelated();
            RenderTrackDetailSidebar(); RenderTrackSection();
            app.Run(() => LoadTrackDetailArtworkAsync(state.Track, generation));
            var token = app.Navigation.Token;
            await Task.WhenAll(
                state.CommentsLoading ? Comments.LoadAsync(state.Track.Id, generation, token) : Task.CompletedTask,
                state.RelatedLoading ? LoadTrackDetailRelatedAsync(state.Track.Id, generation, token) : Task.CompletedTask,
                state.SidebarLoading ? LoadTrackDetailSidebarAsync(state.Track.Id, generation, token) : Task.CompletedTask,
                state.MetadataLoading ? LoadTrackDetailMetadataAsync(state.Track.Id, generation, token) : Task.CompletedTask,
                section != TrackSection.Overview && !state.Sections.ContainsKey(section)
                    ? LoadTrackSectionAsync(section, generation, token) : Task.CompletedTask);
        });
    }

    private async Task LoadTrackSectionAsync(TrackSection section, long generation, CancellationToken token, string? cursor = null)
    {
        if (State is not { } state) return;
        var id = state.Track.Id;
        var repostRevision = trackRepostRevision;
        State = state with { SectionLoading = true, SectionError = "" };
        RenderTrackSection();
        try
        {
            var result = await app.Api.GetTrackSectionAsync(id, TrackSectionApi(section), cursor, token);
            if (!IsCurrent(id, generation) || Section.Value != section) return;
            var sections = new Dictionary<TrackSection, LibraryPage>(State!.Sections);
            var previous = sections.GetValueOrDefault(section);
            sections[section] = new(cursor == null ? result.Items : (previous?.Items ?? []).Concat(result.Items).DistinctBy(item => item.Key).ToArray(),
                result.NextHref == cursor || cursor != null && result.Items.Length == 0 ? null : result.NextHref);
            if (section == TrackSection.Reposts && repostRevision != trackRepostRevision && app.User() is { } actor)
                sections[section] = social.ChangeMembership(sections[section], social.UserItem(actor), social.Reposted(id));
            State = State with { Sections = sections, SectionLoading = false };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            if (!IsCurrent(id, generation) || Section.Value != section) return;
            failedTrackSectionCursor = cursor;
            State = State! with { SectionLoading = false, SectionError = app.Error(error) };
        }
        RenderTrackSection();
    }

    internal void RenderTrackSection()
    {
        if (State is not { } state) return;
        var section = Section.Value;
        var overview = section == TrackSection.Overview;
        Overview.IsVisible = overview; SectionContent.IsVisible = !overview;
        SectionSkeleton.SetActive(!overview && state.SectionLoading);
        if (overview) return;
        var items = state.Sections.GetValueOrDefault(section)?.Items ?? [];
        var related = section == TrackSection.Related;
        SectionCards.IsVisible = !related; trackDetailSectionTracks.IsVisible = related;
        SectionSkeleton.CompactList = false;
        SectionSkeleton.SetGeometry(related ? 160 : 170, 4, related);
        SectionSkeleton.Height = related ? TrackRowLayout.Stride * 3 : 240;
        SectionSkeleton.IsVisible = state.SectionLoading;
        trackDetailSectionEmpty.Text = state.SectionError.Length > 0 ? UiText.Get("track.section.loadFailed") : section switch
        {
            TrackSection.Reposts => UiText.Get("track.reposts.empty"), TrackSection.Albums => UiText.Get("track.albums.empty"),
            TrackSection.Playlists => UiText.Get("track.playlists.empty"), _ => UiText.Get("track.related.empty")
        };
        trackDetailSectionEmpty.IsVisible = !state.SectionLoading && items.Length == 0;
        views.Tracks(trackSectionTrackList, related ? items.Select(item => item.Track).OfType<SoundCloudTrack>() : []);
        SetTrackSectionCardItems(related ? [] : items);
    }

    internal void CheckTrackSectionEnd()
    {
        if (app.Page.Value != Page.Track || Section.Value == TrackSection.Overview ||
            State is not { SectionLoading: false } state || app.Navigation.Current.Pending) return;
        var host = Section.Value == TrackSection.Related ? trackDetailSectionTracks : SectionCards;
        if (host is ViewportItemsHost { IsReady: false }) return;
        var cursor = state.Sections.GetValueOrDefault(Section.Value)?.NextHref;
        if (cursor == null || cursor == failedTrackSectionCursor || Scroll.ViewportHeight <= 0) return;
        if (SmoothScroll.Maximum(Scroll) - Scroll.VerticalOffset > Math.Max(160, Scroll.ViewportHeight * .5)) return;
        app.Run(() => LoadTrackSectionAsync(Section.Value, app.Navigation.Generation, app.Navigation.Token, cursor));
    }
}
