using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

// All edits stay in this account's in-memory draft.
internal sealed partial class StudioDraft : IDisposable
{
    private readonly WindowRuntime runtime;
    private readonly Action<StudioTrack?> pick;
    private readonly StudioPreview preview;
    private readonly StackPanel form = new StackPanel().Vertical().Spacing(16);
    private readonly TextBlock heading = new TextBlock().FontSize(22).SemiBold().CenterVertical();
    private readonly TextBlock warning = Message();
    private readonly TextBlock error = Message();
    private readonly LoadingSpinner spinner = new LoadingSpinner().Width(18).Height(18);
    private readonly PlaylistEditorChoice type;
    private readonly PlaylistEditorChoice license;
    private readonly StackPanel list = new StackPanel().Vertical().Spacing(5);
    private readonly Grid single;
    private readonly Grid titleBlock;
    private readonly Grid artistBlock;
    private readonly TextBlock tracksLabel = new TextBlock().Text(T("common.tracks")).FontSize(18).SemiBold().CenterVertical();
    private readonly Image artwork = new Image().StretchMode(Stretch.UniformToFill);
    private readonly Button removeArtwork;
    private readonly Button replace;
    private readonly TrackWaveform waveform = new TrackWaveform().Height(48).CenterVertical();
    private readonly StudioTrackEditor trackEditor;
    private UploadQuota? quota;
    private bool binding, disposed;

    internal StudioRelease Release { get; }
    internal Grid View { get; }
    internal ScrollViewer Scroll { get; } = Scroller();
    internal TextBox Title { get; } = Input();
    internal TextBox Artist { get; } = Input();
    internal TextBox Genre { get; } = Input();
    internal TextBox Tags { get; } = Input(4000);
    internal MultiLineTextBox Description { get; } = Multiline();
    internal PlaylistPrivacySelector Privacy { get; }
    internal bool IsPrivate => Release.IsPrivate;
    internal bool PreviewPlaying => preview.Playing;
    internal Button Back { get; }
    internal Button Discard { get; }
    internal InAppPopup DiscardPopup { get; } = new();
    internal Button ConfirmDiscard { get; }
    internal Button CancelDiscard { get; }
    internal Button Add { get; }

    internal StudioDraft(StudioRelease release, WindowRuntime runtime, Action clear,
        Action back, Action submit, Action<StudioTrack?> pick, StudioPreview preview, StudioTrackEditor trackEditor)
    {
        Release = release;
        this.runtime = runtime;
        this.pick = pick;
        this.preview = preview;
        this.trackEditor = trackEditor;
        preview.Failed = () => Error("audio.stream.decodeFailed");
        Back = Icon("x-mark", "common.close", back, TrackButtons.Glass).Width(40);
        ((MaterialTrackButton)Back).UseLightGlassFinish();
        Discard = RedGlass(Icon("trash", "studio.discard", ToggleDiscard, TrackButtons.Glass).Width(40));
        var draftActions = TrackButtons.Connected(Discard, Back);
        CancelDiscard = TrackButtons.Action(new TextBlock().Text(T("common.cancel")), () => DiscardPopup.Close(), TrackButtons.Text, 36);
        ConfirmDiscard = RedGlass(TrackButtons.Action(new TextBlock().Text(T("common.delete")).Foreground(Color.White),
            () => { if (DiscardPopup.IsOpen) clear(); }, TrackButtons.Glass, 36));
        var prompt = new GlassCard { HoverEnabled = false }.Background(PopupAppearance.Surface).CornerRadius(18).Padding(16)
            .Child(new StackPanel().Vertical().Spacing(12).Children(
                new TextBlock().Text(T("studio.confirmDiscard")).FontSize(15).SemiBold().CenterHorizontal(),
                new StackPanel().Horizontal().Spacing(8).CenterHorizontal().Children(CancelDiscard, ConfirmDiscard)));
        DiscardPopup.InitializePopup(prompt, () => Discard.TranslateRect(new Rect(Point.Zero, Discard.Bounds.Size), runtime.Window),
            () => MenuPlacement.Below, alignCenter: true, keepTriggerClear: () => true);
        Submit = ActionButton("upload-simple", "studio.uploadTrack", submit);
        Add = ActionButton("plus", "studio.uploadMore", () => pick(null));
        replace = Icon("arrows-clockwise", "studio.replace", () => pick(Release.Tracks[0]));
        type = new PlaylistEditorChoice(T("playlist.edit.releaseType"),
            ("album", T("common.album")), ("ep", "EP"), ("separate", T("studio.separate")));
        type.Select("album");
        type.Changed = () => SelectType(type.Value);
        Privacy = new PlaylistPrivacySelector(value => { Release.IsPrivate = value; Privacy!.Select(value); }, compact: true);
        Privacy.Select(true, animate: false);
        var actions = new StackPanel().Horizontal().Spacing(10).CenterVertical().Children(
            Privacy.Width(300).CenterVertical(), Submit.CenterVertical(), draftActions.CenterVertical());
        var header = new Grid().Columns("*,Auto,Auto").Spacing(10).Children(
            heading.TextTrimming(TextTrimming.CharacterEllipsis), spinner.Column(1).CenterVertical(), actions.Column(2));

        Title.OnTextChanged(text =>
        {
            if (binding) return;
            if (Release.Multiple) Release.Title = text;
            else Release.Tracks[0].Title = text;
        });
        Artist.OnTextChanged(text =>
        {
            if (binding) return;
            Release.Set(StudioField.Artist, text);
            RefreshRowArtists();
        });
        Genre.OnTextChanged(text => { if (!binding) Release.Set(StudioField.Genre, text); });
        Tags.OnTextChanged(text => { if (!binding) Release.Set(StudioField.Tags, text); });
        Description.OnTextChanged(text => { if (!binding) Release.Set(StudioField.Description, text); });
        titleBlock = Field("common.title", Title);
        artistBlock = Field("common.artist", Artist);
        var fields = new Grid().Columns("*,*").Rows("Auto,Auto").Spacing(14).Children(
            titleBlock, artistBlock.Column(1), Field("common.genre", Genre).Row(1),
            Field("playlist.edit.tags", Tags).Row(1).Column(1));

        removeArtwork = Icon("x-mark", "common.remove", RemoveArtwork, TrackButtons.Glass).Right().Top().Margin(6).IsVisible(false);
        var placeholder = new StackPanel().Vertical().Spacing(8).Center().Children(
            Icons.View("image", 38, TextAppearance.MutedIcon).CenterHorizontal(), Caption(T("artwork.label")).CenterHorizontal());
        var change = TrackButtons.Icon(new Grid().Width(150).Height(150).Children(placeholder, artwork),
            () => runtime.Run(PickArtworkAsync), TrackButtons.Tonal, 150).CornerRadius(18).Hint(T("playlist.actions.changeArtwork"));
        var cover = new Border().Width(150).Height(150).BorderThickness(0).CornerRadius(18).ClipToBounds()
            .Child(new Grid().Children(change, removeArtwork));
        var metadata = new Grid().Columns("Auto,*").Spacing(20).Children(cover, fields.Column(1).CenterVertical());

        var play = PreviewButton(() => Release.Tracks[0], out var playGlyph);
        singleGlyph = playGlyph;
        waveform.SeekRequested += fraction => preview.Toggle(Release.Tracks[0], fraction);
        single = new Grid().Columns("Auto,*,Auto,Auto").Spacing(12).Children(play.CenterVertical(), waveform.Column(1),
            time.Column(2).CenterVertical(), replace.Column(3).CenterVertical());
        var trackHeader = new Grid().Columns("Auto,Auto,*").Children(
            tracksLabel.Margin(0, 0, 12, 0), Add.Column(1), fileName.Column(2).Margin(12, 0, 0, 0).CenterVertical());
        var description = Field("common.description", Description);
        license = new PlaylistEditorChoice(T("common.license"), ("all-rights-reserved", T("license.allRightsReserved")),
            ("cc-by", T("license.cc.attribution")), ("cc-by-sa", T("license.cc.shareAlike")),
            ("cc-by-nd", T("license.cc.noDerivatives")), ("cc-by-nc", T("license.cc.nonCommercial")),
            ("cc-by-nc-sa", "CC BY-NC-SA"), ("cc-by-nc-nd", "CC BY-NC-ND"));
        license.Select("all-rights-reserved");
        licenseField = Field("common.license", license);
        typeField = Field("playlist.edit.releaseType", type).Column(1);
        var settings = new StudioDetails(new StackPanel().Vertical().Spacing(14).Children(
            new Grid().Columns("*,*").Spacing(14).Children(Shared("playlist.edit.label", StudioField.Label),
                Shared("playlist.edit.buyLink", StudioField.PurchaseUrl, 2000).Column(1)),
            advanced, new Grid().Columns("*,*").Spacing(14).Children(licenseField, typeField)));

        form.Children(header, error, warning, metadata, single, trackHeader, list, description, settings);
        Transfer = new StudioTransferView(() =>
        {
            if (attempt is { Saving: false }) sending?.Cancel();
        });
        Scroll.Content = new Grid().Margin(StudioDetails.Inset, 0, 0, 0).Children(form, Transfer.Body);
        View = new Grid().Children(new DockPanel().LastChildFill().Children(Transfer.Header.DockTop(), Scroll));
        preview.Progress = RenderProgress;
        RefreshFiles();
        LoadEmbeddedArtwork();
    }

    private readonly Grid licenseField, typeField;
    private readonly StackPanel advanced = new StackPanel().Vertical().Spacing(12);
    private readonly TextBlock fileName = Caption("").TextTrimming(TextTrimming.CharacterEllipsis);
    private readonly TextBlock time = Caption("").TextAlignment(TextAlignment.Center);
    private readonly Image singleGlyph;

    private void ToggleDiscard()
    {
        if (DiscardPopup.IsOpen) DiscardPopup.Close();
        else DiscardPopup.ShowPopup(Discard, CancelDiscard);
    }

    internal void SelectType(string value)
    {
        type.Select(value);
        Release.Type = value switch { "ep" => StudioReleaseType.Ep, "separate" => StudioReleaseType.Separate, _ => StudioReleaseType.Album };
        UpdateMode();
    }

    private void UpdateMode()
    {
        heading.Text = T(!Release.Multiple ? "studio.newTrack" : Release.HasRelease ? "studio.newRelease" : "studio.separate");
        titleBlock.IsVisible = !Release.Multiple || Release.HasRelease;
        // The artist field fills the first line for a batch without an album title.
        artistBlock.Column(titleBlock.IsVisible ? 1 : 0).ColumnSpan(titleBlock.IsVisible ? 1 : 2);
    }

    private void RefreshFiles()
    {
        binding = true;
        Title.Text = Release.Multiple ? Release.Title : Release.Tracks[0].Title;
        Artist.Text = Release.Get(StudioField.Artist);
        Genre.Text = Release.Get(StudioField.Genre);
        Tags.Text = Release.Get(StudioField.Tags);
        Description.Text = Release.Get(StudioField.Description);
        binding = false;
        UpdateMode();
        tracksLabel.IsVisible = typeField.IsVisible = list.IsVisible = Release.Multiple;
        licenseField.ColumnSpan(Release.Multiple ? 1 : 2);
        single.IsVisible = advanced.IsVisible = fileName.IsVisible = !Release.Multiple;
        Clear(advanced);
        if (!Release.Multiple)
        {
            var track = Release.Tracks[0];
            // The waveform resamples its bars to fit. Reserve the entire timer width
            // before playback so proportional digits and seeking cannot change it.
            time.Width = track.File.Duration?.TotalSeconds switch
            {
                < 600 => 80,
                < 3600 => 96,
                < 36000 => 120,
                _ => 140
            };
            fileName.Text = Path.GetFileName(track.File.Path);
            advanced.Add(TrackDetails(track));
            LoadWaveform(track, waveform);
        }
        else CancelWaveform();
        RefreshRows();
        UpdateQuota(quota);
    }

    internal void ChangeFiles(IReadOnlyList<StudioAudioFile> files, StudioTrack? replace)
    {
        if (replace != null && !Release.Tracks.Contains(replace)) return;
        preview.Stop();
        trackEditor.Close(immediate: true);
        if (!needsReview) error.IsVisible = false;
        if (replace == null) Release.Add(files);
        else replace.File = files[0];
        RefreshFiles();
    }

    internal void UpdateQuota(UploadQuota? value)
    {
        quota = value;
        var key = Release.Warning(value);
        warning.Text = key == null ? "" : T(key);
        warning.IsVisible = key != null;
    }

    internal void SetBusy(bool busy)
    {
        spinner.IsActive = busy;
        Submit.IsEnabled = !busy && !needsReview;
        Add.IsEnabled = replace.IsEnabled = list.IsEnabled = !busy;
    }

    internal void Error(string key) { error.Text = T(key); error.IsVisible = true; }

    internal void Resume()
    {
        if (!Uploading && !Release.Multiple && decoding == null && !waveform.HasSamples)
            LoadWaveform(Release.Tracks[0], waveform);
    }

    internal void Suspend()
    {
        preview.Stop();
        CancelWaveform();
        trackEditor.Close(immediate: true);
        type.CloseMenu();
        license.CloseMenu();
        DiscardPopup.Close(immediate: true, restoreFocus: false);
        FinishRowChange();
    }

    /// <summary>Releases resources held by the draft</summary>
    public void Dispose()
    {
        disposed = true;
        sending?.Cancel();
        Transfer.Hide();
        trackEditor.Close(immediate: true);
        rowChange.Stop();
        DiscardPopup.Dispose();
        preview.Dispose();
        CancelWaveform();
        RemoveArtwork();
        View.Dispose();
    }
}
