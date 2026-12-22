/**
 * Builds checks for the wire format shared with BrowserRequestCommand.IsValid.
 * The API origin may be remapped for fixtures only after checking the original URL.
 * @param {string} apiOrigin
 */
function createValidators(apiOrigin) {
  const id = (value) => Number.isSafeInteger(value) && value > 0;
  const noIds = (c) => !c.user_id && !c.track_id && !c.artist_id && !c.playlist_id;
  const userAndTrack = (c) => id(c.user_id) && id(c.track_id);
  const artist = (c) => id(c.user_id) && id(c.artist_id) && c.user_id !== c.artist_id && !c.track_id;

  // A command may carry only the payload belonging to its operation.
  const payloads = {
    edit: 'playlist-edit',
    playlist: 'playlist-create',
    chat: 'chat',
    comment: 'comment-write',
    detail: 'track-read',
    url: 'api-get',
    context_urn: 'play-history',
    audio: 'audio',
    session: 'session-update',
  };
  const fields = Object.entries(payloads);
  function validEnvelope(command) {
    return fields.every(([key, operation]) => command[key] == null || command.operation === operation);
  }

  const sessionFields = new Set([
    'client_id',
    'access_token',
    'user_agent',
    'data_dome_client_id',
    'app_version',
    'app_locale',
    'session_id',
    'verified_user_id',
  ]);

  /** Updates must belong to this client and to the session already bound to the page. */
  function validSession(next, account) {
    return (
      next != null &&
      next.client_id === account.client_id &&
      Object.keys(next).every((key) => sessionFields.has(key)) &&
      typeof next.access_token === 'string' &&
      /^[A-Za-z0-9._-]{1,4096}$/.test(next.access_token) &&
      (account.session_id == null || next.session_id === account.session_id)
    );
  }

  function validPlaylistCreate(command) {
    const p = command.playlist;
    return (
      noIds(command) &&
      p &&
      id(p.user_id) &&
      id(p.track_id) &&
      typeof p.title === 'string' &&
      p.title.trim().length > 0 &&
      p.title.length <= 255 &&
      !/[\u0000-\u001f\u007f-\u009f]/.test(p.title) &&
      ['public', 'private'].includes(p.sharing)
    );
  }

  const readPaths = [
    /^\/users\/soundcloud(%3[Aa]|:)users(%3[Aa]|:)[1-9][0-9]*\/web-profiles$/,
    /^\/system-playlists\/soundcloud(%3A|:)system-playlists(%3A|:)[A-Za-z0-9%:_-]+$/i,
    /^\/(mixed-selections|me|me\/track_likes\/ids|me\/track_reposts\/ids|me\/playlist_likes\/ids|me\/playlist_reposts\/ids|search(?:\/(tracks|users|albums|playlists|playlists_without_albums))?|stream|resolve|tracks|me\/library\/(all|stations)|me\/play-history\/(contexts|tracks))$/,
    /^\/media\//,
    /^\/((tracks|playlists)\/[1-9][0-9]*|tracks\/[1-9][0-9]*\/(comments|related|reposters|albums|playlists_without_albums)|users\/[1-9][0-9]*(\/(likes|followings|followings\/ids|followers|tracks|playlists|playlists_without_albums|albums|comments))?|stream\/users\/[1-9][0-9]*(\/reposts)?)$/,
  ];
  function readUrl(value) {
    try {
      if (typeof value !== 'string' || value.length > 8192) return null;
      const url = new URL(value);
      // Check the real API address before remapping local smoke-test fixtures.
      if (url.origin !== 'https://api-v2.soundcloud.com' || url.username || url.password || url.hash)
        return null;
      if (!readPaths.some((pattern) => pattern.test(url.pathname))) return null;
      return new URL(url.pathname + url.search, apiOrigin);
    } catch {
      return null;
    }
  }

  function validPlaylistEdit(command) {
    const edit = command.edit;
    const ids = (value) => value == null || (Array.isArray(value) && value.length <= 500 && value.every(id));
    if (!edit || !id(edit.user_id) || !id(edit.playlist_id) || !noIds(command)) return false;
    if (edit.kind === 'update') {
      const update = edit.update;
      return (
        update &&
        update.user_id === edit.user_id &&
        update.playlist_id === edit.playlist_id &&
        !edit.track_id &&
        edit.artwork == null &&
        typeof update.title === 'string' &&
        update.title.trim() === update.title &&
        update.title.length > 0 &&
        update.title.length <= 255 &&
        !/[\u0000-\u001f\u007f-\u009f]/.test(update.title) &&
        typeof update.description === 'string' &&
        update.description.length <= 4000 &&
        !/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/.test(update.description) &&
        ['public', 'private'].includes(update.sharing) &&
        ids(update.track_ids) &&
        ids(update.expected_track_ids) &&
        validPlaylistMetadata(update.metadata)
      );
    }
    if (edit.update != null) return false;
    if (edit.kind === 'remove') return id(edit.track_id) && edit.artwork == null;
    if (edit.kind === 'delete' || edit.kind === 'reset-secret') return !edit.track_id && edit.artwork == null;
    if (
      edit.kind !== 'artwork' ||
      edit.track_id ||
      typeof edit.artwork !== 'string' ||
      edit.artwork.length > 1398104
    )
      return false;
    try {
      const bytes = atob(edit.artwork);
      return (
        bytes.length >= 4 &&
        bytes.length <= 1048576 &&
        bytes.charCodeAt(0) === 255 &&
        bytes.charCodeAt(1) === 216 &&
        bytes.charCodeAt(bytes.length - 2) === 255 &&
        bytes.charCodeAt(bytes.length - 1) === 217
      );
    } catch {
      return false;
    }
  }

  function validPlaylistMetadata(value) {
    if (value == null) return true;
    if (
      typeof value !== 'object' ||
      Array.isArray(value) ||
      Object.keys(value).some(
        (key) =>
          ![
            'permalink',
            'genre',
            'tag_list',
            'release_date',
            'playlist_type',
            'purchase_url',
            'label_name',
            'license',
          ].includes(key),
      )
    )
      return false;
    const text = (key, max) =>
      value[key] == null ||
      (typeof value[key] === 'string' &&
        value[key].length <= max &&
        !/[\u0000-\u001f\u007f-\u009f]/.test(value[key]));
    if (
      !text('genre', 255) ||
      !text('tag_list', 4000) ||
      !text('label_name', 255) ||
      !text('purchase_url', 2000)
    )
      return false;
    if (
      value.permalink != null &&
      (typeof value.permalink !== 'string' || !/^[a-zA-Z0-9_-]{1,255}$/.test(value.permalink))
    )
      return false;
    if (value.release_date != null && value.release_date !== '') {
      if (typeof value.release_date !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value.release_date))
        return false;
      const date = new Date(value.release_date + 'T00:00:00.000Z');
      if (
        !Number.isFinite(date.getTime()) ||
        date.toISOString().slice(0, 10) !== value.release_date ||
        date.getUTCFullYear() === 0
      )
        return false;
    }
    if (
      value.playlist_type != null &&
      !['playlist', 'album', 'ep', 'single', 'compilation'].includes(value.playlist_type)
    )
      return false;
    if (
      value.license != null &&
      ![
        'all-rights-reserved',
        'no-rights-reserved',
        'cc-by',
        'cc-by-sa',
        'cc-by-nd',
        'cc-by-nc',
        'cc-by-nc-sa',
        'cc-by-nc-nd',
        'cc0',
      ].includes(value.license)
    )
      return false;
    if (value.purchase_url) {
      try {
        const url = new URL(value.purchase_url);
        if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password) return false;
      } catch {
        return false;
      }
    }
    return true;
  }

  function validBody(body, limit) {
    return (
      typeof body === 'string' &&
      body.length <= limit &&
      body.trim().length > 0 &&
      !/[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f]/.test(body)
    );
  }

  function validChat(command) {
    const chat = command.chat;
    if (!noIds(command) || !chat || !id(chat.user_id)) return false;
    const { kind, recipient_id, body, cursor } = chat;
    if (kind === 'list') return !recipient_id && body == null && validChatCursor(chat);
    if (!id(recipient_id) || recipient_id === chat.user_id) return false;
    if (kind === 'send') return cursor == null && validBody(body, 20000);
    if (kind === 'read') return cursor == null && body == null;
    return kind === 'thread' && body == null && validChatCursor(chat);
  }

  /** A cursor may only continue the same account and conversation. */
  function validChatCursor(d) {
    if (d.cursor == null) return true;
    if (typeof d.cursor !== 'string' || d.cursor.length > 8192) return false;
    try {
      const url = new URL(d.cursor);
      return (
        url.origin === 'https://api-v2.soundcloud.com' &&
        !url.username &&
        !url.password &&
        !url.hash &&
        url.pathname ===
          `/users/${d.user_id}/conversations` + (d.kind === 'thread' ? `/${d.recipient_id}/messages` : '')
      );
    } catch {
      return false;
    }
  }

  function validHistoryContext(value) {
    if (value == null) return true;
    if (
      typeof value !== 'string' ||
      value.length === 0 ||
      value.length > 2048 ||
      /[^A-Za-z0-9:_-]/.test(value)
    )
      return false;
    if (/^soundcloud:system-playlists:[A-Za-z0-9:_-]+$/.test(value)) return true;
    const match = /^soundcloud:(?:playlists|users):([0-9]+)$/.exec(value);
    return !!match && Number.isSafeInteger(Number(match[1])) && Number(match[1]) > 0;
  }

  function validTrackRead({ detail }) {
    if (!detail || !id(detail.track_id)) return false;
    const { kind, cursor, comment_id } = detail;
    const sort = detail.sort ?? 'NEWEST';
    if (
      cursor != null &&
      (typeof cursor !== 'string' || !cursor.length || cursor.length > 2048 || /[\x00-\x1f\x7f]/.test(cursor))
    )
      return false;
    if (kind === 'comments') return !comment_id && ['NEWEST', 'OLDEST', 'TIMESTAMP'].includes(sort);
    if (sort !== 'NEWEST') return false;
    if (kind === 'replies') return id(comment_id);
    return (kind === 'sidebar' || kind === 'quality') && !comment_id && cursor == null;
  }

  function validCommentWrite(command) {
    const comment = command.comment;
    if (!noIds(command) || !comment || !id(comment.track_id)) return false;
    const { kind, comment_id, body, timestamp } = comment;
    if (kind === 'delete') return id(comment_id) && body == null && timestamp == null;
    if (kind !== 'create' || comment_id || !validBody(body, 1000)) return false;
    return timestamp == null || (Number.isFinite(timestamp) && timestamp >= 0 && timestamp <= 86400000);
  }

  return {
    validEnvelope,
    validSession,
    readUrl,
    playlistCreate: validPlaylistCreate,
    playlistEdit: validPlaylistEdit,
    chat: validChat,
    trackRead: validTrackRead,
    commentWrite: validCommentWrite,
    history: (c) =>
      !c.user_id && !c.artist_id && !c.playlist_id && id(c.track_id) && validHistoryContext(c.context_urn),
    like: (c) => userAndTrack(c) && typeof c.liked === 'boolean',
    repost: (c) => !c.user_id && id(c.track_id) && typeof c.reposted === 'boolean',
    playlistLike: (c) => id(c.user_id) && id(c.playlist_id) && !c.track_id && typeof c.liked === 'boolean',
    playlistRepost: (c) => !c.user_id && !c.track_id && id(c.playlist_id) && typeof c.reposted === 'boolean',
    playlistAdd: (c) => userAndTrack(c) && id(c.playlist_id),
    follow: (c) => artist(c) && typeof c.following === 'boolean',
    followSignature: (c) => artist(c) && !c.playlist_id,
  };
}
