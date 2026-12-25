using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class StudioDraft
{
    private sealed record Row(StudioTrack Track, Image Glyph, TextBox Title, TextBlock Artist, Grid Info);
    private readonly AnimationClock rowChange = new(TimeSpan.FromMilliseconds(280), Easing.CubicBezier(.28, 0, .2, 1));
    private Row? changingRow;
    private readonly List<Row> rows = [];
    private StudioTrack? playingRow;
    private StudioTrack? active;
    private Image? detailGlyph;
    private TrackWaveform? detailWave;
    private static readonly Color RowSurface = Color.FromRgb(32, 32, 36);
    internal TextBox? TrackTitle { get; private set; }
    internal TextBox? TrackArtist { get; private set; }

    private Button PreviewButton(Func<StudioTrack> track, out Image glyph)
    {
        glyph = Icons.View("play-solid", 16);
        var play = (MaterialTrackButton)TrackButtons.Icon(glyph, () => preview.Toggle(track()), TrackButtons.Glass, 38);
        play.UseLightGlassFinish();
        return play.Hint(T("playback.playPause"));
    }

    private void RefreshRowArtists()
    {
        FinishRowChange();
        foreach (var row in rows) row.Artist.Text = Release.Get(StudioField.Artist, row.Track);
    }

    private void RefreshRows()
    {
        FinishRowChange();
        Clear(list);
        rows.Clear();
        playingRow = null;
        if (!Release.Multiple) { RenderProgress(); return; }
        foreach (var track in Release.Tracks)
        {
            var index = rows.Count;
            var play = PreviewButton(() => track, out var glyph);
            var title = Input().MinHeight(0).Height(20).Text(track.Title).OnTextChanged(text => track.Title = text);
            var artist = Caption(Release.Get(StudioField.Artist, track)).TextTrimming(TextTrimming.CharacterEllipsis);
            title.GotFocus += () => { if (changingRow?.Title == title) FinishRowChange(); };
            var actions = new StackPanel().Horizontal().Spacing(2).CenterVertical().Children(
                Icon("caret-up", "common.moveUp", () => Move(track, -1)).IsEnabled(index > 0),
                Icon("caret-down", "common.moveDown", () => Move(track, 1)).IsEnabled(index + 1 < Release.Tracks.Count),
                Icon("pencil-simple", "studio.editTrack", () => EditTrack(track)),
                Icon("x-mark", "common.remove", () => RemoveTrack(track)));
            var name = Caption(Path.GetFileName(track.File.Path)).TextTrimming(TextTrimming.CharacterEllipsis);
            var info = new Grid().Columns("Auto,Auto,*").Spacing(7).Children(
                artist.MaxWidth(160), Caption("·").Column(1), name.Column(2));
            rows.Add(new(track, glyph, title, artist, info));
            list.Add(new Border().CornerRadius(14).Background(RowSurface).BorderThickness(0).Padding(12, 6)
                .Child(new Grid().Columns("Auto,*,Auto,Auto").Spacing(12).MinHeight(49).Children(
                    play.CenterVertical(),
                    new StackPanel().Vertical().Spacing(4).CenterVertical().Column(1).Children(title, Handle(track, index, info)),
                    Caption(Duration(track.File.Duration)).CenterVertical().Column(2), actions.Column(3))));
        }
        RenderProgress();
    }

    private Border Handle(StudioTrack track, int index, Grid info)
    {
        var handle = new Border().Background(Color.Transparent).BorderThickness(0)
            .Child(info.IsHitTestVisible(false)).Hint(T("studio.drag"));
        handle.Cursor = CursorType.Hand;
        var target = index;
        Border RowAt(int i) => (Border)list.Children[i];
        handle.MouseDown += e =>
        {
            if (e.Button != MouseButton.Left) return;
            runtime.Window.CaptureMouse(handle);
            RowAt(index).Opacity = .6;
            e.Handled = true;
        };
        handle.MouseMove += e =>
        {
            if (!handle.IsMouseCaptured) return;
            var center = handle.Bounds.Center.Y;
            var y = handle.Bounds.Y + e.GetPosition(handle).Y;
            var step = RowAt(1).Bounds.Y - RowAt(0).Bounds.Y;
            if (step <= 0) return;
            var next = Math.Clamp(index + (int)Math.Round((y - center) / step), 0, rows.Count - 1);
            RowAt(target).Background = RowSurface;
            target = next;
            if (target != index) RowAt(target).Background = Color.FromRgb(39, 61, 93);
            e.Handled = true;
        };
        handle.MouseUp += e =>
        {
            if (!handle.IsMouseCaptured || e.Button != MouseButton.Left) return;
            runtime.Window.ReleaseMouseCapture();
            RowAt(index).Opacity = 1;
            e.Handled = true;
            if (index != target) Move(track, target - index);
        };
        return handle;
    }

    private void Move(StudioTrack track, int delta)
    {
        Release.Move(track, delta);
        RefreshRows();
    }

    internal void RemoveTrack(StudioTrack track)
    {
        if (preview.Current == track) preview.Stop();
        Release.Remove(track);
        RefreshFiles();
    }

    internal void EditTrack(StudioTrack track)
    {
        if (disposed || !Release.Multiple || !Release.Tracks.Contains(track) || trackEditor.Dialog.IsOpen) return;
        // A pencil click can land while the previous modal is fading out.
        // Retire that form before binding the next one, even for the same track.
        trackEditor.Close(immediate: true);
        FinishRowChange();
        active = track;
        var original = TrackValues(track);
        void Changed() => trackEditor.SetChanged(TrackValues(track) != original);

        Action<string> Override(StudioField field)
        {
            var inherited = !track.Overrides.ContainsKey(field);
            return value =>
            {
                // Undoing a local edit must also restore inheritance from the release.
                if (inherited && value == Release.Get(field)) track.Overrides.Remove(field);
                else Release.Set(field, value, track);
                Changed();
            };
        }

        TextBox InputFor(string value, Action<string> assign, int limit = 255) =>
            EditorForm.Input(max: limit).Text(value).OnTextChanged(text => { assign(text); Changed(); });

        TrackTitle = InputFor(track.Title, text => track.Title = text);
        TrackArtist = EditorForm.Input().Text(original.Artist).OnTextChanged(Override(StudioField.Artist));
        var description = EditorForm.Description().Text(original.Description);
        description.OnTextChanged(Override(StudioField.Description));
        var play = PreviewButton(() => track, out detailGlyph);
        detailWave = new TrackWaveform().Height(44);
        detailWave.SeekRequested += fraction => preview.Toggle(track, fraction);
        var basic = new StackPanel().Vertical().Spacing(16).Margin(24, 0, 24, 24).Children(
            new Grid().Columns("Auto,*,Auto").Spacing(10).Children(play.CenterVertical(), detailWave.Column(1),
                Icon("arrows-clockwise", "studio.replace", () => pick(track)).Column(2).CenterVertical()),
            EditorForm.Group(EditorForm.Row(T("common.title"), TrackTitle),
                EditorForm.Row(T("common.artist"), TrackArtist),
                EditorForm.Row(T("common.description"), description, multiline: true)));

        var genre = EditorForm.Input(T("playlist.edit.genrePlaceholder")).Text(original.Genre).OnTextChanged(Override(StudioField.Genre));
        var tags = EditorForm.Input(T("playlist.edit.addTags"), 4000).Text(original.Tags).OnTextChanged(Override(StudioField.Tags));
        var release = new StackPanel().Vertical().Spacing(12).Margin(24, 0, 24, 24).Children(
            EditorForm.Section(T("playlist.edit.categories"),
                EditorForm.Row(T("common.genre"), genre), EditorForm.Row(T("playlist.edit.tags"), tags)),
            EditorForm.Section(T("playlist.edit.release"),
                EditorForm.Row(T("studio.composer"), InputFor(track.Composer, text => track.Composer = text)),
                EditorForm.Row(T("studio.publisher"), InputFor(track.Publisher, text => track.Publisher = text)),
                EditorForm.Row(T("studio.isrc"), InputFor(track.Isrc, text => track.Isrc = text, 12)),
                new Grid().Columns("*,Auto").Spacing(12).Margin(16, 2).Children(
                    new TextBlock().Text(T("studio.explicit")).FontSize(14).Foreground(TrackButtons.OnSurface).CenterVertical(),
                    MaterialSwitch.Create(track.Explicit, value => { track.Explicit = value; Changed(); }).Column(1))));
        trackEditor.Show(runtime.Window, basic, release, FinishTrack);
        if (detailWave == null) return;
        LoadWaveform(track, detailWave);
        RenderProgress();
    }

    private (string Title, string Artist, string Description, string Genre, string Tags, string Composer,
        string Publisher, string Isrc, bool Explicit) TrackValues(StudioTrack track) =>
        (track.Title, Release.Get(StudioField.Artist, track), Release.Get(StudioField.Description, track),
            Release.Get(StudioField.Genre, track), Release.Get(StudioField.Tags, track),
            track.Composer, track.Publisher, track.Isrc, track.Explicit);

    internal void CloseTrack() => trackEditor.Close();

    private void FinishTrack()
    {
        CancelWaveform();
        var row = rows.Find(item => item.Track == active);
        active = null;
        detailGlyph = null;
        detailWave = null;
        TrackTitle = TrackArtist = null;
        if (disposed || row == null) return;

        var titleChanged = row.Title.Text != row.Track.Title;
        var artistChanged = row.Artist.Text != Release.Get(StudioField.Artist, row.Track);
        if (!titleChanged && !artistChanged) return;
        changingRow = row;
        if (DesktopMotion.PrefersReducedMotion()) { FinishRowChange(); return; }
        var swapped = false;
        rowChange.TickCallback = t =>
        {
            if (!swapped && t >= .5)
            {
                UpdateRowText(row);
                swapped = true;
            }
            var opacity = Math.Abs(2 * t - 1);
            if (titleChanged) row.Title.Opacity = opacity;
            if (artistChanged) row.Info.Opacity = opacity;
        };
        rowChange.CompletedCallback = FinishRowChange;
        rowChange.Start();
    }

    private void UpdateRowText(Row row)
    {
        row.Title.Text = row.Track.Title;
        row.Artist.Text = Release.Get(StudioField.Artist, row.Track);
    }

    private void FinishRowChange()
    {
        if (changingRow is not { } row) return;
        rowChange.Stop();
        changingRow = null;
        UpdateRowText(row);
        row.Title.Opacity = row.Info.Opacity = 1;
    }

    private void RenderProgress()
    {
        var current = preview.Current;
        void Paint(StudioTrack track, Image glyph, TrackWaveform? wave = null)
        {
            var playing = track == current && preview.Playing;
            glyph.Source = Icons.Source(playing ? "pause-solid" : "play-solid");
            if (wave == null) return;
            wave.IsPlaying = playing;
            wave.Progress = track == current ? preview.Fraction : 0;
        }
        if (!Release.Multiple)
        {
            Paint(Release.Tracks[0], singleGlyph, waveform);
            time.Text = $"{TrackText.FormatTime(preview.Position)} / {Duration(Release.Tracks[0].File.Duration)}";
        }
        var playing = preview.Playing ? current : null;
        if (Release.Multiple && playingRow != playing)
        {
            foreach (var row in rows)
                if (row.Track == playingRow || row.Track == playing) Paint(row.Track, row.Glyph);
            playingRow = playing;
        }
        if (active != null && detailGlyph != null) Paint(active, detailGlyph, detailWave);
    }
}
