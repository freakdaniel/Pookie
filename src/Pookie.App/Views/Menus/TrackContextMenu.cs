using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Resolves the current track and queue occurrence at command time for recycled rows.</summary>
internal sealed class TrackContextMenu(PlaybackQueue playbackQueue, Action refreshQueue,
    Action<SoundCloudTrack, FrameworkElement> open, Action<SoundCloudTrack> radio, Func<SoundCloudTrack, bool> canStartRadio,
    Action<SoundCloudTrack, bool> enqueue, Action<SoundCloudTrack> playlist, Func<bool> canEdit,
    Action<SoundCloudTrack> share, Action<SoundCloudTrack> copyLink, Action<SoundCloudTrack> repost, Func<SoundCloudTrack, bool> canRepost)
{
    internal void ChangeManualQueue(Action change) { change(); refreshQueue(); }

    internal AnimatedContextMenu Attach(FrameworkElement root, Func<SoundCloudTrack?> track, Func<long?>? entryId = null, bool extraActions = false)
    {
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        void Item(string id, string label, string icon, Action execute, Func<bool> enabled, bool opensDialog = false)
        {
            var command = PopupAppearance.MenuCommand("pookie.queue." + id, label, icon);
            root.Commands.Register(command, execute, enabled);
            menu.Item(command, opensDialog);
        }
        Item("open", UiText.Get("track.openPage"), "music-notes", () => { if (track() is { } item) open(item, root); }, () => track() != null);
        Item("radio", UiText.Get("radio.startFromTrack"), "broadcast", () => { if (track() is { } item) radio(item); },
            () => track() is { } item && canStartRadio(item));
        Item("next", UiText.Get("queue.actions.playNext"), "skip-forward", () => { if (track() is { } item) enqueue(item, true); }, () => track() != null);
        Item("add", UiText.Get("queue.actions.add"), "queue", () => { if (track() is { } item) enqueue(item, false); }, () => track() != null);
        Item("playlist", UiText.Get("playlist.actions.addTrack"), "playlist-plus", () => { if (track() is { } item) playlist(item); },
            () => track() != null && canEdit(), opensDialog: true);
        Item("share", UiText.Get("common.share"), "arrow-square-out", () => { if (track() is { } item) share(item); },
            () => track() != null, opensDialog: true);
        if (extraActions)
        {
            Item("copy", UiText.Get("share.link.copy"), "copy", () => { if (track() is { } item) copyLink(item); }, () => track() != null);
            Item("repost", UiText.Get("reposts.action.repost"), "repeat", () => { if (track() is { } item) repost(item); },
                () => track() is { } item && canRepost(item));
        }
        if (entryId != null)
        {
            int Index() => playbackQueue.Snapshot.ManualUpcoming.ToList().FindIndex(entry => entry.EntryId == entryId());
            Item("up", UiText.Get("queue.actions.moveUp"), "caret-up", () => ChangeManualQueue(() => playbackQueue.MoveManual(entryId()!.Value, Index() - 1)), () => Index() > 0);
            Item("down", UiText.Get("queue.actions.moveDown"), "caret-down", () => ChangeManualQueue(() => playbackQueue.MoveManual(entryId()!.Value, Index() + 1)),
                () => Index() >= 0 && Index() < playbackQueue.Snapshot.ManualUpcoming.Count - 1);
            Item("remove", UiText.Get("queue.actions.remove"), "x", () => ChangeManualQueue(() => playbackQueue.RemoveManual(entryId()!.Value)), () => Index() >= 0);
        }
        PopupAppearance.Attach(root, menu);
        return menu;
    }
}
