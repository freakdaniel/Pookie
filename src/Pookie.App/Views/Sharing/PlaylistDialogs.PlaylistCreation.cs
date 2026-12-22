using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class PlaylistDialogs
{
    internal TextBox PlaylistCreateName { get; private set; } = null!;

    internal TextBlock PlaylistCreateMessage { get; private set; } = null!;

    internal FrameworkElement PlaylistCreateForm { get; private set; } = null!;

    internal PlaylistPrivacySelector PlaylistCreatePrivacy { get; private set; } = null!;

    internal PlaylistCreateAction PlaylistCreateAction { get; private set; } = null!;

    internal Button PlaylistCreatePublic { get; private set; } = null!;
    internal Button PlaylistCreatePrivate { get; private set; } = null!;
    internal Button PlaylistCreateSave { get; private set; } = null!;

    internal bool PlaylistCreateIsPrivate { get; private set; }
    internal bool PlaylistCreateUnconfirmed { get; private set; }
    private readonly HashSet<WebSession> pendingPlaylistCreates = [];

    private FrameworkElement PlaylistCreationView()
    {
        PlaylistCreateName = new TextBox().Placeholder(UiText.Get("playlist.edit.title")).MaxLength(255)
            .Background(Color.Transparent).BorderThickness(0).Padding(0).Height(28).FontSize(14);
        PlaylistCreateName.OnTextChanged(_ => RefreshPlaylistCreation());
        var name = new GlassCard { HoverEnabled = false }.CornerRadius(14).Padding(16, 10).Height(48).Child(PlaylistCreateName);
        PlaylistCreatePrivacy = new PlaylistPrivacySelector(SetPlaylistPrivacy);
        PlaylistCreatePublic = PlaylistCreatePrivacy.Public; PlaylistCreatePrivate = PlaylistCreatePrivacy.Private;
        PlaylistCreateSave = TrackButtons.Action(new TextBlock().Text(UiText.Get("playlist.actions.createAndAdd")).FontSize(14).SemiBold(),
            () => Ui.Runtime.Run(CreatePickerPlaylistAsync), TrackButtons.Glass, 44);
        ((MaterialTrackButton)PlaylistCreateSave).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)PlaylistCreateSave).UseGlassAccentStateLayer();
        PlaylistCreateAction = new PlaylistCreateAction(PlaylistCreateSave);
        PlaylistCreateMessage = new TextBlock().FontSize(12).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).MaxHeight(44).IsVisible(false);
        PlaylistCreateForm = new StackPanel().Vertical().Margin(24, 0, 24, 24).Children(
            name.Margin(0, 0, 0, 18), PlaylistCreatePrivacy,
            PlaylistCreateMessage.Margin(0, 18, 0, 0), PlaylistCreateAction);
        return PlaylistCreateForm;
    }

    private void ResetPlaylistCreation()
    {
        PlaylistDialogPages.Show(false, animate: false);
        playlistPickerSection.Value = false;
        PlaylistCreateAction.Reveal(false, animate: false);
        PlaylistCreateUnconfirmed = false;
        PlaylistCreateName.Text = ""; SetPlaylistCreationMessage("");
        PlaylistCreateIsPrivate = false;
        RefreshPlaylistCreation();
    }

    internal void ShowPlaylistCreation(bool create)
    {
        if (!Ui.DialogsView.PlaylistDialog.IsOpen || PlaylistPickerClosing || PlaylistDialogPages.Creating == create) return;
        if (create && PlaylistCreateName.Text.Length == 0) PlaylistCreateIsPrivate = PlaylistPickerTarget?.Sharing == "private";
        PlaylistDialogPages.Show(create);
        playlistPickerSection.Value = create;
        if (create)
        {
            RefreshPlaylistCreation(); FitPlaylistCreation(); PlaylistCreateName.Focus();
        }
        else
        {
            if (PlaylistPickerLoading.Loading) PlaylistDialogContent.SetLoadingSize(true); else FitPlaylistList();
            playlistPickerFocus.Focus();
        }
    }

    internal void SetPlaylistPrivacy(bool isPrivate)
    { PlaylistCreateIsPrivate = isPrivate; RefreshPlaylistCreation(); }

    private void FitPlaylistCreation()
    {
        var width = PlaylistDialogContent.BodyBounds.Width > 0 ? PlaylistDialogContent.BodyBounds.Width : PlaylistDialogContent.PreferredWidth;
        PlaylistCreateForm.Measure(new(width, double.PositiveInfinity));
        PlaylistDialogPages.FormHeight = PlaylistCreateForm.DesiredSize.Height + PlaylistDialogPages.HeaderHeight +
            PlaylistCreateAction.TargetHeight - PlaylistCreateAction.CurrentHeight;
        PlaylistDialogPages.InvalidateMeasure();
        PlaylistDialogContent.FitCreation(PlaylistDialogPages.FormHeight, animate: Ui.DialogsView.PlaylistDialog.IsOpen);
    }

    private void SetPlaylistCreationMessage(string text)
    {
        PlaylistCreateMessage.Text = text; PlaylistCreateMessage.IsVisible = text.Length > 0;
        if (PlaylistDialogPages?.Creating == true) FitPlaylistCreation();
    }

    private void RefreshPlaylistCreation()
    {
        if (PlaylistCreateSave == null) return;
        var busy = Ui.Runtime.Api.Session is { } session && pendingPlaylistCreates.Contains(session);
        PlaylistCreateName.IsEnabled = PlaylistCreatePublic.IsEnabled = PlaylistCreatePrivate.IsEnabled = !busy && !PlaylistCreateUnconfirmed;
        PlaylistCreatePrivacy.Select(PlaylistCreateIsPrivate);
        var valid = PlaylistCreateName.Text.Trim() is { Length: > 0 and <= 255 } title && !title.Any(char.IsControl);
        PlaylistCreateAction.Reveal(PlaylistCreateName.Text.Length > 0 || busy || PlaylistCreateUnconfirmed,
            animate: Ui.DialogsView.PlaylistDialog?.IsOpen == true && PlaylistDialogPages.Creating);
        TrackButtons.SetAvailability(PlaylistCreateSave, valid && !Ui.Runtime.Demo && Ui.Identity.User != null && Ui.Runtime.Api.Session != null && !PlaylistCreateUnconfirmed && !busy, busy);
        if (PlaylistDialogPages?.Creating == true) FitPlaylistCreation();
    }

    internal async Task CreatePickerPlaylistAsync()
    {
        if (PlaylistPickerTarget is not { } track || Ui.Identity.User is not { } user || Ui.Runtime.Api.Session is not { } session ||
            !PlaylistDialogPages.Creating || PlaylistCreateUnconfirmed) return;
        var title = PlaylistCreateName.Text.Trim();
        var sharing = PlaylistCreateIsPrivate ? "private" : "public";
        if (!new PlaylistCreateRequest(user.Id, track.Id, title, sharing).IsValid() || !pendingPlaylistCreates.Add(session)) return;
        var generation = playlistPickerGeneration;
        SetPlaylistCreationMessage(""); RefreshPlaylistCreation();
        try
        {
            // Seed the playlist in the same POST: a second add request would risk
            // an empty playlist after interruption and duplicate the first track.
            var playlist = await Ui.Runtime.Api.CreatePlaylistAsync(user.Id, title, sharing, track.Id, Ui.Runtime.Lifetime.Token);
            if (Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session) return;
            InvalidatePlaylistLibrary(playlist.Id);
            if (generation != playlistPickerGeneration) return;
            if (playlistPickerIds.Add(playlist.Id)) PlaylistChoices.Add(PlaylistChoice(LibraryData.FromPlaylist(playlist), user.Id, track, session, generation, confirmed: true));
            SetPlaylistPickerMessage("");
            PlaylistCreateName.Text = "";
            ShowPlaylistCreation(false);
            FitPlaylistList();
            Ui.Navigation.Status.Value = UiText.Get("playlist.status.createdWithTrack");
        }
        catch (Exception error)
        {
            if (Ui.Runtime.IsDisposed || generation != playlistPickerGeneration || Ui.Runtime.Api.Session != session) return;
            // A lost response is not proof of a failed write. Never replay POST.
            PlaylistCreateUnconfirmed = error is not SoundCloudException { StatusCode: >= 400 and < 500 };
            SetPlaylistCreationMessage(PlaylistCreateUnconfirmed
                ? UiText.Get("playlist.create.checkBeforeRetry")
                : WindowFeedback.FriendlyError(error));
        }
        finally
        {
            pendingPlaylistCreates.Remove(session);
            if (!Ui.Runtime.IsDisposed) RefreshPlaylistCreation();
        }
    }

    internal void InvalidatePlaylistLibrary(long playlistId, bool details = true)
    {
        Ui.Library.InvalidateLibrarySource("collections");
        if (details) Ui.Profiles.InvalidateProfilePlaylist(playlistId);
        if (details)
            foreach (var key in Ui.LibraryView.State.Details.Where(pair => pair.Value.Item.Playlist?.Id == playlistId).Select(pair => pair.Key).ToArray())
                Ui.LibraryView.State.Details.Remove(key);
    }
}
