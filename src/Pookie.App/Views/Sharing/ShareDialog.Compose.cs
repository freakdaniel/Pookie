using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal TextBox RecipientSearch => SearchGlass.Input;
    internal MultiLineTextBox ComposeText = null!;
    internal StackPanel RecipientChoices = null!, RecipientPicker = null!;
    internal FrameworkElement ComposeFields = null!, RecipientEmpty = null!;
    internal ScrollViewer RecipientResults = null!;
    internal TextBlock RecipientName = null!, RecipientDetails = null!, RecipientEmptyTitle = null!, RecipientEmptyText = null!;
    internal Image RecipientEmptyArt = null!;
    private Image SelectedAvatar = null!;
    internal Button RecipientEdit = null!;
    internal DialogSearchField SearchGlass = null!;
    internal ShareMessageField MessageField = null!;
    internal Button Send = null!;
    internal TextBlock SendLabel = null!;
    internal BusyButtonContent SendBusy = null!;
    private bool SendBusyHeld;
    internal SoundCloudUser? Recipient;
    private CancellationTokenSource? Search;
    private long SearchRevision;
    private readonly DispatcherTimer SearchTimer = new(TimeSpan.FromMilliseconds(350));

    private FrameworkElement ShareComposeView()
    {
        var search = SearchGlass = new DialogSearchField(UiText.Get("chats.contacts.searchPlaceholder"), TextAppearance.MutedIcon);
        RecipientSearch.OnTextChanged(_ => { StopShareSearch(); if (Tab.Value == 1 && Recipient == null) SearchTimer.Start(); });
        RecipientSearch.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; SearchTimer.Stop(); context.Run(SearchRecipientsAsync); } });
        SearchTimer.Tick += () => { SearchTimer.Stop(); context.Run(SearchRecipientsAsync); };
        RecipientChoices = new StackPanel().Vertical().Spacing(2);
        RecipientResults = new ScrollViewer().MaxHeight(204).Background(Color.Transparent).BorderThickness(0).Padding(0, 0, 18, 0).Content(RecipientChoices);
        RecipientEmptyArt = new Image().Source(ImageSource.FromResource<ShareDialog>("Pookie.App.Assets.Stickle.route.png"))
            .Width(104).Height(100).StretchMode(Stretch.Uniform).CenterHorizontal();
        RecipientEmptyTitle = new TextBlock().FontSize(19).SemiBold().CenterHorizontal();
        RecipientEmptyText = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap)
            .TextAlignment(TextAlignment.Center).MaxWidth(300).CenterHorizontal();
        RecipientEmpty = new StackPanel().Vertical().Spacing(10).Margin(12, 12, 30, 12).Children(
            RecipientEmptyArt, RecipientEmptyTitle, RecipientEmptyText).IsVisible(false);
        RecipientPicker = new StackPanel().Vertical().Spacing(12).Children(search.Margin(0, 0, 18, 0), RecipientResults, RecipientEmpty);
        RecipientName = new TextBlock().FontSize(14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis).Left();
        RecipientDetails = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis).Left();
        SelectedAvatar = ShareAvatar();
        RecipientEdit = TrackButtons.Icon(Icons.View("pencil-simple", 18), () => { SetRecipient(null); context.Run(SearchRecipientsAsync); }, TrackButtons.Glass, 36).Hint(UiText.Get("share.recipients.change"));
        ((MaterialTrackButton)RecipientEdit).UseLightGlassFinish();
        var selected = new Grid().Columns("40,*,Auto").Rows("56").Spacing(12).Margin(0, 0, 18, 0).Children(ShareAvatarFrame(SelectedAvatar),
            new StackPanel().Vertical().Spacing(3).CenterVertical().Column(1).Children(RecipientName, RecipientDetails),
            RecipientEdit.Column(2).CenterVertical());
        ComposeText = new MultiLineTextBox().Placeholder(UiText.Get("share.track.notePlaceholder")).Wrap(true).MaxLength(2000).FontSize(14)
            .BorderThickness(0).Padding(16, 12, 34, 12).Background(Color.Transparent).Foreground(TrackButtons.OnSurface);
        MessageField = new ShareMessageField(ComposeText);
        ComposeText.OnTextChanged(_ => RefreshShareCompose());
        SendLabel = new TextBlock().Text(UiText.Get("chats.send.action")).FontSize(13).SemiBold().Foreground(Color.White);
        SendBusy = new BusyButtonContent(SendLabel).Initialize();
        Send = TrackButtons.Action(SendBusy, () => context.Run(SendMessageAsync), TrackButtons.Glass, 44).Margin(0, 0, 18, 0);
        ((MaterialTrackButton)Send).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)Send).UseGlassAccentStateLayer();
        ComposeFields = new StackPanel().Vertical().Spacing(12).Children(selected, MessageField, Send);
        return new StackPanel().Vertical().Spacing(12).Children(RecipientPicker, ComposeFields);
    }

    private void StopShareSearch()
    { ShareSearchLoading(false); ++SearchRevision; SearchTimer.Stop(); Search?.Cancel(); Search?.Dispose(); Search = null; }

    private void ResetShareCompose()
    { Recipient = null; RecipientSearch.Text = ""; ComposeText.Text = ""; ClearShareRecipientChoices(); RefreshShareCompose(); }

    internal void SetRecipient(SoundCloudUser? user)
    {
        StopShareSearch(); Recipient = user; if (user != null) LoadShareAvatar(SelectedAvatar, user); RefreshShareCompose();
        SetShareMessage(user != null && delivery.Pending.ContainsKey(user.Id) ? UiText.Get("chats.send.pendingForRecipient") : ""); FitShareContent();
        if (Dialog.IsOpen && context.Window().FocusManager.FocusedElement is TextBox or MultiLineTextBox) FocusAnchor.Focus();
    }

    private void RefreshShareCompose(bool snap = false)
    {
        if (Send == null) return;
        RecipientPicker.IsVisible = Recipient == null;
        ComposeFields.IsVisible = Recipient != null;
        RecipientName.Text = Recipient?.Username ?? "";
        RecipientDetails.Text = string.IsNullOrWhiteSpace(Recipient?.FullName) ? UiText.Get("share.recipients.label") : Recipient.FullName;

        var busy = Sending || SendBusyHeld;
        SendBusy.SetBusy(busy, !snap);
        RecipientEdit.IsEnabled = ComposeText.IsEnabled = !Sending;
        var available = !busy && Recipient is { Id: > 0 } recipient && recipient.Id != context.User()?.Id &&
            !delivery.Pending.ContainsKey(recipient.Id) &&
            context.User() != null && context.Api.Session != null && Link.Text.Length > 0 &&
            ShareContent.SharedMessageDraft("", ComposeText.Text, Link.Text).Length <= ChatRequest.MaxBodyLength;
        TrackButtons.SetAvailability(Send, available, busy);
        Send.Transitions = snap ? [] : [Transition.Create(UIElement.OpacityProperty, 220)];
        Send.Opacity = busy ? .72 : 1;
    }

    internal async Task SearchRecipientsAsync()
    {
        if (!Dialog.IsOpen || Closing || Tab.Value != 1 || Recipient != null) return;
        StopShareSearch();
        var revision = SearchRevision; var generation = Generation; var session = context.Api.Session; var account = context.User()?.Id;
        if (session == null || account == null)
        {
            ClearShareRecipientChoices();
            SetShareMessage(UiText.Get("auth.required.chooseRecipient"));
            return;
        }
        Search = CancellationTokenSource.CreateLinkedTokenSource(context.Lifetime);
        var token = Search.Token;
        var query = RecipientSearch.Text.Trim();
        var local = delivery.Conversations.Select(c => c.Recipient).Where(u => u.Id != account &&
            Pookie.App.Playback.TrackFilter.MatchesText(u.Username + " " + u.FullName, query)).ToArray();
        void ShowUsers(IEnumerable<SoundCloudUser> users)
        {
            ClearShareRecipientChoices();
            RecipientEmpty.IsVisible = false;
            foreach (var user in users.Where(u => u.Id > 0 && u.Id != account).DistinctBy(u => u.Id).Take(12))
            {
                var avatar = ShareAvatar();
                var subtitle = !string.IsNullOrWhiteSpace(user.FullName) && user.FullName != user.Username ? user.FullName
                    : delivery.Conversations.Any(c => c.Recipient.Id == user.Id) ? UiText.Get("chats.recentConversation") : UiText.Get("profile.soundcloudTitle");
                var row = new Grid().Columns("40,*,20").Rows("*").Spacing(12).Children(ShareAvatarFrame(avatar),
                    new StackPanel().Vertical().Spacing(4).CenterVertical().Column(1).Children(
                        new TextBlock().Text(user.Username).FontSize(14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis).Left(),
                        new TextBlock().Text(subtitle).FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis).Left()),
                    Icons.View("arrow-right", 16, TextAppearance.MutedIcon).CenterVertical().Column(2));
                var button = TrackButtons.Action(row, () => SetRecipient(user), TrackButtons.Text, 64).Padding(10, 4).CornerRadius(16);
                row.HorizontalAlignment = HorizontalAlignment.Stretch;
                RecipientChoices.Add(button); LoadShareAvatar(avatar, user);
            }
            RecipientResults.IsVisible = RecipientChoices.Children.Count > 0;
        }
        void ShowEmptyIfNeeded(bool noMatches)
        {
            if (RecipientChoices.Children.Count == 0)
            {
                RecipientResults.IsVisible = false; RecipientEmpty.IsVisible = true;
                RecipientEmptyArt.IsVisible = noMatches;
                RecipientEmptyTitle.Text = noMatches ? UiText.Get("share.recipients.empty") : UiText.Get("share.recipients.prompt");
                RecipientEmptyText.Text = noMatches ? UiText.Get("share.recipients.noMatchDescription") : UiText.Get("share.recipients.searchHelp");
            }
        }
        ShowUsers(local);
        if (query.Length < 2) ShowEmptyIfNeeded(false);
        SetShareMessage("");
        if (query.Length < 2) return;
        ShareSearchLoading(true);
        try
        {
            var result = await context.Api.SearchResultsAsync(query, SearchSection.People, token);
            if (context.Disposed() || revision != SearchRevision || generation != Generation || context.Api.Session != session || context.User()?.Id != account || Tab.Value != 1 || Recipient != null) return;
            ShowUsers(local.Concat(result.Items.Select(i => i.User).OfType<SoundCloudUser>()));
            ShowEmptyIfNeeded(true);
            FitShareContent();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!context.Disposed() && revision == SearchRevision && generation == Generation) SetShareMessage(context.FriendlyError(error)); }
        finally { if (!context.Disposed() && revision == SearchRevision && generation == Generation) ShareSearchLoading(false); }
    }

    private void ShareSearchLoading(bool loading)
    {
        SearchGlass?.Glyph.SetLoading(loading);
    }

    private void ClearShareRecipientChoices()
    {
        var previous = RecipientChoices.Children.ToArray(); RecipientChoices.Clear();
        foreach (var child in previous.OfType<IDisposable>()) child.Dispose();
    }

    private Image ShareAvatar() => Icons.Avatar(40).Source(Icons.Source("user", TextAppearance.MutedIcon));
    private static Border ShareAvatarFrame(Image avatar) => new Border().Width(40).Height(40).CornerRadius(20)
        .Background(TrackButtons.TonalSurface).ClipToBounds().Child(avatar).CenterVertical();

    private void LoadShareAvatar(Image image, SoundCloudUser user)
    {
        var generation = Generation; var session = context.Api.Session;
        image.Source = Icons.Source("user", TextAppearance.MutedIcon);
        if (string.IsNullOrWhiteSpace(user.AvatarUrl)) return;
        context.Run(async () =>
        {
            var source = await context.Images.SharedArtworkAsync(user.AvatarUrl);
            if (!context.Disposed() && generation == Generation && context.Api.Session == session && Dialog.IsOpen &&
                Tab.Value == 1 && image.FindVisualRoot() == context.Window() && source != null) image.Source = source;
        });
    }
}
