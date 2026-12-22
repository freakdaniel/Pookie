using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal ScrollViewer UserCommentsScroll { get; private set; } = null!;

    internal StackPanel UserCommentsBody { get; private set; } = null!;
    internal StackPanel UserSidebarComments { get; private set; } = null!;
    private FrameworkElement userCommentsSection = null!;
    private UserCommentPage? renderedUserComments;

    private long renderedCommentsUser, renderedUserCommentsGeneration;
    private string renderedUserCommentsStatus = "";

    private void RenderUserComments(UserProfileState state)
    {
        var pending = state.Loading.Contains(UserSection.Comments) && state.Comments == null;
        var error = state.Errors.GetValueOrDefault(UserSection.Comments) ?? "";
        userCommentsSection.IsVisible = state.Comments is { Comments.Length: > 0 } || pending || error.Length > 0;
        SetUserLoading(UserCommentsLoading, pending && state.Comments == null, LoadingRowStyle.Compact, 246);
        var status = error;
        if (renderedCommentsUser == state.User.Id && renderedUserCommentsGeneration == Ui.Navigation.NavigationGeneration &&
            ReferenceEquals(renderedUserComments, state.Comments) && renderedUserCommentsStatus == status) return;
        renderedCommentsUser = state.User.Id; renderedUserCommentsGeneration = Ui.Navigation.NavigationGeneration;
        renderedUserComments = state.Comments; renderedUserCommentsStatus = status;
        UserSidebarComments.Clear(); UserCommentsBody.Clear();
        foreach (var entry in state.Comments?.Comments.Take(3) ?? []) UserSidebarComments.Add(UserCommentView(entry, preview: true));
        foreach (var entry in state.Comments?.Comments ?? []) UserCommentsBody.Add(UserCommentView(entry, preview: false));
        if (error.Length > 0)
            UserSidebarComments.Add(TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retryDownload")).FontSize(12),
                () => Ui.Runtime.Run(() => LoadUserSectionAsync(UserSection.Comments, Ui.Navigation.NavigationGeneration, Ui.Navigation.History.Token, CachedProfile!.FailedCursors.GetValueOrDefault(UserSection.Comments))), TrackButtons.Text, 30).Padding(0).Left());
    }

    internal void ClearUserComments()
    {
        UserSidebarComments.Clear(); UserCommentsBody.Clear(); renderedUserComments = null;
        renderedCommentsUser = renderedUserCommentsGeneration = 0; renderedUserCommentsStatus = "";
    }

    private FrameworkElement UserCommentView(UserComment entry, bool preview)
    {
        var title = string.IsNullOrWhiteSpace(entry.Track?.Title) ? UiText.Get("comments.track.unavailable") : UiText.Format("comments.track.named", entry.Track.Title);
        var track = new TextBlock().Text(title).FontSize(preview ? 12 : 14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        if (entry.Track?.Id is > 0) Ui.AttachTrackTitle(track, () => entry.Track);
        var date = new TextBlock().Text(PlaylistMetadata.PublicationDate(entry.Comment.CreatedAt)).FontSize(10).Foreground(ShellAppearance.Muted).CenterVertical();
        var body = new CommentTextBlock().Text(entry.Comment.Body).FontSize(preview ? 13 : 14).FontWeight(FontWeight.Normal).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap);
        if (preview) body.MaxHeight(72).TextTrimming(TextTrimming.CharacterEllipsis);
        return new StackPanel().Vertical().Spacing(6).Children(
            new Grid().Columns("*,Auto").Rows("Auto").Spacing(10).Children(track.Column(0), date.Column(1)), body);
    }
}
