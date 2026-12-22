using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatMusicAttachmentsAsync(ChatFixtureTransport transport)
    {
        const string firstUrl = "https://soundcloud.com/fixture/track";
        const string secondUrl = "https://soundcloud.com/fixture/second-track";
        const string thirdUrl = "https://soundcloud.com/fixture/third-track";
        var original = _chat.Page.Music.Cache[firstUrl].Track!;
        _chat.Page.Music.Remember(secondUrl, LibraryItem.FromTrack(original with { Id = 103, Title = "Second attachment", PermalinkUrl = secondUrl }));
        _chat.Page.Music.Remember(thirdUrl, LibraryItem.FromTrack(original with { Id = 104, Title = "Third attachment", PermalinkUrl = thirdUrl }));
        _artwork.Loader.LibraryCoverCache[103] = ImageSource.FromBgraPixels(1, 1, [220, 100, 40, 255], hasAlpha: false);
        _artwork.Loader.LibraryCoverCache[104] = ImageSource.FromBgraPixels(1, 1, [35, 150, 230, 255], hasAlpha: false);
        const string mention = "Привет, смотри какой трек — " + firstUrl + ", классный!";
        const string multiple = "Послушай три трека:\n" + firstUrl + "\n" + secondUrl + "\n" + thirdUrl;
        transport.AddIncoming(mention); transport.AddOwn(multiple); await _chat.Page.Data.RefreshAsync();
        await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(row => row.Message?.Body == multiple && row.Attachments.Children.Count == 3) &&
            _chat.Page.Messages.Rows.Any(row => row.Message?.Body == mention && row.Body.MusicCount == 1 && row.Body.MusicBounds[0].Width > 30));
        var mentionBubble = _chat.Page.Messages.Rows.Single(row => row.Message?.Body == mention);
        var multipleBubble = _chat.Page.Messages.Rows.Single(row => row.Message?.Body == multiple);
        await WaitForLikedLayoutAsync(() => mentionBubble.Motion.Opacity > .999 && multipleBubble.Motion.Opacity > .999 && !_chat.Page.Scroll.State.ToBottom);
        var views = multipleBubble.Attachments.Children.OfType<ChatCompactMusicView>().ToArray();
        await WaitForLikedLayoutAsync(() => views.All(view => view.Row.Cover.Source is ImageSource source &&
            Math.Max(source.PixelWidth, source.PixelHeight) <= _artwork.Loader.CompactArtworkSide(view.Row.Cover.Width)));
        await WaitForLikedLayoutAsync(() => multipleBubble.MusicBackdrop.Source != null);
        await WaitForLikedLayoutAsync(() => multipleBubble.MusicBackdrop.Opacity > .999 && views.All(view => view.Loading.Reveal > .999));
        if (multipleBubble.Bubble.ActualWidth is < 323 or > 340)
            throw new InvalidOperationException("Short music attachments did not use a compact minimum width.");
        if (mentionBubble.Body.Text != mention || !mentionBubble.Body.IsVisible || views.Length != 3 ||
            views.Any(view => Math.Abs(view.Row.Cover.ActualWidth - 44) > 1 / Window.DpiScale || view.ActualHeight > 65 || view.Item?.Track == null) ||
            multipleBubble.Attachments.FindVisualChild<TrackWaveform>() != null || multipleBubble.Bubble.ActualHeight > 290 ||
            multipleBubble.Bubble.Background != ShellAppearance.Raised || multipleBubble.Content.CaptionBackground != ChatBubbleRow.ChatOutgoingColor || multipleBubble.Body.Text != "Послушай три трека:")
            throw new InvalidOperationException("Chat mentions lost their inline link or multiple attachments did not reuse compact search rows.");
        CaptureUiPreview("chats-music-attachments");
        var narrow = new ChatBubbleRow(_chat.Page.BubbleBindings); narrow.Bind(mentionBubble.Message!);
        narrow.Bubble.Measure(new(240, 1000)); narrow.Bubble.Arrange(new(0, 0, 240, narrow.Bubble.DesiredSize.Height));
        if (narrow.Body.DesiredSize.Height <= 22 || narrow.Body.Bounds.Right > narrow.Bubble.Bounds.Right)
            throw new InvalidOperationException("Inline music mentions failed to wrap in a narrow conversation.");
        narrow.Clear();
        var chip = mentionBubble.Body.MusicBounds[0]; var point = new Point(chip.X + 9, chip.Y + chip.Height / 2);
        var originalTrack = _playbackState.CurrentTrack?.Id; var generation = _playbackState.PlayGeneration;
        MoveActionPointer(point); PressActionPointer(point, true); PressActionPointer(point, false);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
        if (_track.Details.State?.Track.Id != 101 || _playbackState.CurrentTrack?.Id != originalTrack || _playbackState.PlayGeneration != generation)
            throw new InvalidOperationException("A message's inline music title did not open its track without changing playback.");
        await _navigation.PageCoordinator.MoveAsync(-1); _chat.Page.Session.PollTimer.Stop();
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Chats && _chat.Page.Messages.Rows.Any(row => row.Message?.Body == multiple && row.Attachments.Children.Count == 3));
        multipleBubble = _chat.Page.Messages.Rows.Single(row => row.Message?.Body == multiple);
        views = multipleBubble.Attachments.Children.OfType<ChatCompactMusicView>().ToArray();
        var sourceVersion = _queue.State.SourceVersion;
        try
        {
            var selected = await _chat.Page.Music.SelectCompactAsync(views[0]);
            if (selected is not { Toggle: false, Track.Id: 101 } ||
                !_queue.State.Snapshot.Source.Select(entry => entry.Track.Id).SequenceEqual(new long[] { 101, 103, 104 }) ||
                _queue.State.Context?.Key != views[0].Group.Key || _queue.State.Current?.SourceIndex != 0)
                throw new InvalidOperationException("Playing an attachment did not create an ordered message-scoped queue.");
            sourceVersion = _queue.State.SourceVersion;
            if (_queue.State.Next()?.Track.Id != 103 || _queue.State.Previous()?.Track.Id != 101)
                throw new InvalidOperationException("Message attachments were not retained for Next/Previous.");
            selected = await _chat.Page.Music.SelectCompactAsync(views[2]);
            if (selected is not { Toggle: false, Track.Id: 104 } || _queue.State.SourceVersion != sourceVersion || _queue.State.Current?.SourceIndex != 2)
                throw new InvalidOperationException("Selecting another attachment rebuilt or escaped its message queue.");
            selected = await _chat.Page.Music.SelectCompactAsync(views[1]);
            if (selected is not { Toggle: false, Track.Id: 103 } || _queue.State.Context?.Key != views[1].Group.Key ||
                _queue.State.Snapshot.Source.Count != 3 || _queue.State.Current?.SourceIndex != 1)
                throw new InvalidOperationException("Selecting a previously skipped attachment lost the message queue.");
            sourceVersion = _queue.State.SourceVersion;
            selected = await _chat.Page.Music.SelectCompactAsync(views[1]);
            if (selected is not { Toggle: true } || _queue.State.SourceVersion != sourceVersion)
                throw new InvalidOperationException("Toggling the selected attachment replaced the message queue.");
            // A recycled row must leave both playback registries and ignore late results.
            var detached = new ChatBubbleRow(_chat.Page.BubbleBindings); detached.Bind(multipleBubble.Message! with { Body = firstUrl + "\n" + secondUrl + "\n" + thirdUrl });
            detached.Bubble.Measure(new(384, 1000)); detached.Bubble.Arrange(new(0, 0, 384, detached.Bubble.DesiredSize.Height));
            if (detached.Body.IsVisible || detached.Footer.Bounds.Bottom > detached.Attachments.Bounds.Bottom || detached.Bubble.ActualHeight > 233)
                throw new InvalidOperationException("Compact attachments without a caption put delivery time on a separate row.");
            var compact = (ChatCompactMusicView)detached.Attachments.Children[0]; detached.Clear();
            if (_chat.Page.Music.CompactRows.TryGetValue(compact.Row.Root, out _) || _rowState.CompactTrackRows.Contains(compact.Row) || compact.IsCurrent())
                throw new InvalidOperationException("Recycling a compact music message retained its playback binding.");
            if (detached.MusicBackdrop.Source != null || !ReferenceEquals(detached.Bubble.Child, detached.Content))
                throw new InvalidOperationException("Recycling a compact music message retained its mixed cover backdrop.");
        }
        finally { _queue.State.Clear(); _queue.QueueLoader.ContextChanged(); _queue.RefreshQueue(); _likes.RefreshLikedPlayback(); }
    }
}
