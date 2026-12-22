/**
 * Only this table pairs a validator with a queued operation. Handlers return
 * the final status and may stream data first. The queue sends completion once.
 * @param {ReturnType<typeof createValidators>} valid
 * @param {object} services Shared transport, profile and site adapters.
 */
function createOperations(valid, services) {
  const {
    send,
    fetchProtected,
    readJson,
    verifyWebsiteProfile,
    followSignature,
    wait,
    ready,
    account,
    identity,
    apiOrigin,
    graphOrigin,
    trackQueries,
    commentQueries,
  } = services;
  let playbackSessionId;

  /** Send ordered UTF-16 chunks without separating a surrogate pair.
   * @param {string} requestId
   * @param {string} text Serialized JSON.
   */
  function sendJson(requestId, text) {
    const chunkSize = 1024;
    for (let start = 0, index = 0; start < text.length;) {
      let end = Math.min(start + chunkSize, text.length);
      if (end < text.length && /[\uD800-\uDBFF]/.test(text[end - 1])) end--;
      send({
        kind: 'json-chunk',
        request_id: requestId,
        chunk_index: index++,
        chunk: text.slice(start, end),
      });
      start = end;
    }
  }

  async function jsonResult(response, context) {
    if (response.ok) sendJson(context.id, (await readJson(response, context)).text);
    return response.status;
  }

  /** Append exactly once, retaining unavailable tracks in their original positions. */
  async function addToPlaylist(command, context) {
    const url = new URL(`/playlists/${command.playlist_id}?representation=full`, apiOrigin);
    const current = await fetchProtected(url, 'GET', context);
    if (!current.ok) {
      return current.status;
    }
    const { json: playlist } = await readJson(current, context);
    if (
      playlist.id !== command.playlist_id ||
      playlist.user?.id !== command.user_id ||
      playlist.is_album ||
      !Array.isArray(playlist.tracks) ||
      playlist.tracks.length !== playlist.track_count
    )
      throw new Error('playlist-not-editable');
    // Keep every existing ID, including private/unavailable placeholders and order.
    const ids = playlist.tracks.map((track) => track.id);
    if (ids.some((id) => !Number.isSafeInteger(id) || id <= 0)) throw new Error('invalid-playlist-tracks');
    if (ids.includes(command.track_id)) {
      return 200;
    }
    if (ids.length >= 500) throw new Error('playlist-full');
    ids.push(command.track_id);
    const result = await fetchProtected(
      new URL(`/playlists/${command.playlist_id}`, apiOrigin),
      'PUT',
      context,
      JSON.stringify({ playlist: { tracks: ids } }),
    );
    return result.status;
  }

  function playlistUpdate(update, playlist) {
    const ids = playlist.tracks?.map((track) => track.id);
    if (
      update.expected_track_ids &&
      (ids?.length !== update.expected_track_ids.length ||
        ids.some((id, index) => id !== update.expected_track_ids[index]))
    )
      throw new Error('playlist-order-changed');
    const metadata = update.metadata || {};
    const fields = Object.fromEntries(
      ['permalink', 'genre', 'tag_list', 'purchase_url', 'label_name', 'license']
        .filter((key) => metadata[key] != null)
        .map((key) => [key, metadata[key]]),
    );
    if (metadata.release_date != null)
      fields.release_date = metadata.release_date ? metadata.release_date + 'T00:00:00.000Z' : null;
    if (metadata.playlist_type != null) {
      fields.playlist_type = metadata.playlist_type === 'playlist' ? null : metadata.playlist_type;
      fields.set_type = metadata.playlist_type === 'playlist' ? 'playlist' : 'album';
    }
    return JSON.stringify({
      playlist: {
        title: update.title,
        description: update.description,
        sharing: update.sharing,
        ...fields,
        ...(update.track_ids ? { tracks: update.track_ids } : {}),
      },
    });
  }

  /** Re-read the owner and order before editing, then confirm the changed snapshot. */
  async function editPlaylist(command, context) {
    const edit = command.edit;
    const url = new URL(`/playlists/${edit.playlist_id}`, apiOrigin);
    const current = await fetchProtected(new URL(`${url.href}?representation=full`), 'GET', context);
    if (!current.ok) {
      return current.status;
    }
    const playlist = (await readJson(current, context)).json;
    if (
      playlist?.id !== edit.playlist_id ||
      playlist.user?.id !== edit.user_id ||
      playlist.is_system_playlist
    )
      throw new Error('playlist-owner-mismatch');
    if (edit.kind === 'reset-secret' && playlist.sharing !== 'private')
      throw new Error('playlist-not-private');
    let body,
      contentType = 'application/json';
    if (edit.kind === 'remove' || edit.update?.track_ids != null || edit.update?.expected_track_ids != null) {
      if (
        !Array.isArray(playlist.tracks) ||
        playlist.tracks.length !== playlist.track_count ||
        playlist.tracks.some((track) => !Number.isSafeInteger(track.id) || track.id <= 0)
      )
        throw new Error('playlist-incomplete');
    }
    if (edit.kind === 'remove') {
      body = JSON.stringify({
        playlist: {
          tracks: playlist.tracks.filter((track) => track.id !== edit.track_id).map((track) => track.id),
        },
      });
    } else if (edit.kind === 'update') {
      body = playlistUpdate(edit.update, playlist);
    } else if (edit.kind === 'artwork') {
      const bytes = Uint8Array.from(atob(edit.artwork), (value) => value.charCodeAt(0));
      body = new FormData();
      body.append('playlist[artwork_data]', new Blob([bytes], { type: 'image/jpeg' }), 'artwork.jpg');
      contentType = null;
    }
    const reset = edit.kind === 'reset-secret';
    const target = reset
      ? new URL(`/soundcloud:playlists:${edit.playlist_id}/secret_token/reset`, apiOrigin)
      : url;
    const response = await fetchProtected(
      target,
      reset ? 'POST' : edit.kind === 'delete' ? 'DELETE' : 'PUT',
      context,
      body,
      !reset,
      contentType,
    );
    if (!response.ok || edit.kind === 'delete') {
      return response.status;
    }
    const confirmed = await fetchProtected(new URL(`${url.href}?representation=full`), 'GET', context);
    if (confirmed.ok) {
      const { text, json } = await readJson(confirmed, context);
      if (
        reset &&
        (json.sharing !== 'private' || !json.secret_token || json.secret_token === playlist.secret_token)
      )
        throw new Error('playlist-secret-unconfirmed');

      sendJson(command.id, text);
    }
    return confirmed.status;
  }

  async function signFollow(command, context) {
    await wait(ready, context);
    const signature = followSignature(command.user_id, command.artist_id);
    if (
      typeof signature !== 'string' ||
      signature.length === 0 ||
      signature.length > 4096 ||
      /[\x00-\x1f\x7f]/.test(signature)
    )
      throw new Error('invalid-follow-signature');
    const text = JSON.stringify({ signature });

    sendJson(command.id, text);
    return 200;
  }

  async function chat(command, context) {
    const d = command.chat;
    if (!identity.userId) {
      const me = await fetchProtected(new URL('/me', apiOrigin), 'GET', context);
      if (!me.ok) {
        return me.status;
      }
      identity.userId = (await readJson(me, context)).json.id;
    }
    if (identity.userId !== d.user_id) throw new Error('chat-account-mismatch');
    const path =
      `/users/${d.user_id}/conversations` +
      (d.kind === 'list' ? '' : `/${d.recipient_id}`) +
      (d.kind === 'thread' ? '/messages' : '');
    const cursor = d.cursor ? new URL(d.cursor) : null;
    const url = new URL(cursor ? cursor.pathname + cursor.search : path, apiOrigin);
    if (d.kind === 'read') {
      const response = await fetchProtected(
        url,
        'PUT',
        context,
        'read=true',
        true,
        'application/x-www-form-urlencoded; charset=UTF-8',
      );
      if (response.ok) sendJson(command.id, '{}');
      return response.status;
    }
    if (d.kind === 'send') {
      const body = JSON.stringify({ contents: d.body });
      return jsonResult(await fetchProtected(url, 'POST', context, body, 'rejected-only'), context);
    }
    url.searchParams.set('limit', '30');
    url.searchParams.set('linked_partitioning', '1');
    return jsonResult(await fetchProtected(url, 'GET', context), context);
  }

  /** Submit one play after verifying both the user and the full track metadata. */
  async function recordPlay(command, context) {
    if (!identity.userId) {
      const response = await fetchProtected(new URL('/me', apiOrigin), 'GET', context);
      if (!response.ok) {
        return response.status;
      }
      const { json: user } = await readJson(response, context);
      if (!Number.isSafeInteger(user.id) || user.id <= 0) throw new Error('invalid-history-user');
      identity.userId = user.id;
    }
    const metadata = await fetchProtected(new URL(`/tracks/${command.track_id}`, apiOrigin), 'GET', context);
    if (!metadata.ok) {
      return metadata.status;
    }
    const { json: track } = await readJson(metadata, context);
    const owner = track.user_id || track.user?.id;
    if (
      track.id !== command.track_id ||
      !Number.isSafeInteger(owner) ||
      owner <= 0 ||
      !Number.isFinite(track.duration) ||
      track.duration <= 0
    )
      throw new Error('invalid-history-track');
    const body = { track_urn: `soundcloud:tracks:${command.track_id}` };
    if (command.context_urn != null) body.context_urn = command.context_urn;
    const response = await fetchProtected(
      new URL('/me/play-history', apiOrigin),
      'POST',
      context,
      JSON.stringify(body),
    );
    if (!response.ok) {
      return response.status;
    }
    // The legacy history write acknowledges with 204 but does not persist tracks.
    // SoundCloud persists them from its authenticated audio/play event. Send only
    // the actual play reported by Pookie after its listened-time threshold.
    playbackSessionId ||= window.crypto.randomUUID();
    const cookie = document.cookie
      .split(';')
      .map((value) => value.trim())
      .find((value) => value.startsWith('sc_anonymous_id='));
    const hydrated = Array.isArray(window.__sc_hydration)
      ? window.__sc_hydration.find((entry) => entry.hydratable === 'anonymousId')?.data
      : null;
    const anonymousId =
      [hydrated, cookie?.slice('sc_anonymous_id='.length)].find(
        (value) => typeof value === 'string' && value.length <= 256 && /^[A-Za-z0-9._-]+$/.test(value),
      ) || playbackSessionId;
    const played = await fetchProtected(
      new URL('/me', apiOrigin),
      'POST',
      context,
      JSON.stringify({
        events: [
          {
            event: 'audio',
            version: 'v1.27.47',
            payload: {
              action: 'play',
              source: 'pookie',
              player_type: 'native',
              track: body.track_urn,
              track_owner: `soundcloud:users:${owner}`,
              in_playlist: command.context_urn?.startsWith('soundcloud:playlists:')
                ? command.context_urn
                : undefined,
              track_length:
                Number.isFinite(track.full_duration) && track.full_duration >= track.duration
                  ? track.full_duration
                  : track.duration,
              track_authorization: track.track_authorization,
              user: `soundcloud:users:${identity.userId}`,
              playhead_position: 0,
              anonymous_id: anonymousId,
              session_id: playbackSessionId,
              url: new URL(location.href).origin + new URL(location.href).pathname,
              // The web application's numeric ID differs from the REST client_id.
              client_id: 46941,
              ts: Date.now(),
              app_version: window.__sc_version || account.app_version,
            },
          },
        ],
        sent_at: new Date().toISOString(),
        auth_token: account.access_token,
      }),
    );
    return played.status;
  }

  async function playlistAction(command, context) {
    const like = command.operation === 'playlist-like';
    const url = new URL(
      like
        ? `/users/${command.user_id}/playlist_likes/${command.playlist_id}`
        : `/me/playlist_reposts/${command.playlist_id}`,
      apiOrigin,
    );
    const response = await fetchProtected(
      url,
      (like ? command.liked : command.reposted) ? 'PUT' : 'DELETE',
      context,
    );
    return response.status;
  }
  async function follow(command, context) {
    await wait(ready, context);
    const url = new URL(`/me/followings/${command.artist_id}`, apiOrigin);
    if (command.following)
      url.searchParams.set('signature', followSignature(command.user_id, command.artist_id));
    const response = await fetchProtected(url, command.following ? 'POST' : 'DELETE', context);
    return response.status;
  }

  async function createPlaylist(command, context) {
    const me = await fetchProtected(new URL('/me', apiOrigin), 'GET', context);
    if (!me.ok) {
      return me.status;
    }
    if ((await readJson(me, context)).json?.id !== command.playlist.user_id)
      throw new Error('playlist-owner-mismatch');
    const d = command.playlist;
    const response = await fetchProtected(
      new URL('/playlists', apiOrigin),
      'POST',
      context,
      JSON.stringify({ playlist: { title: d.title, sharing: d.sharing, tracks: [d.track_id] } }),
    );

    return jsonResult(response, context);
  }

  async function writeComment(command, context) {
    const d = command.comment;
    const input =
      d.kind === 'create'
        ? {
            trackUrn: `soundcloud:tracks:${d.track_id}`,
            body: d.body,
            timestamp: Math.round(d.timestamp ?? 0),
          }
        : { commentUrn: `soundcloud:comments:${d.comment_id}` };
    const response = await fetchProtected(
      new URL('/graphql', graphOrigin),
      'POST',
      context,
      JSON.stringify({ query: commentQueries[d.kind], variables: { input } }),
    );

    return jsonResult(response, context);
  }

  async function readTrack(command, context) {
    const d = command.detail;
    const variables = { trackUrn: `soundcloud:tracks:${d.track_id}` };
    if (d.kind === 'comments')
      variables.options = {
        first: 30,
        repliesFirst: 16,
        sort: d.sort ?? 'NEWEST',
        repliesSort: 'ASCENDING',
        after: d.cursor || null,
      };
    if (d.kind === 'replies') {
      variables.commentUrn = `soundcloud:comments:${d.comment_id}`;
      variables.options = { first: 30, sort: 'ASCENDING', after: d.cursor || null };
    }
    const response = await fetchProtected(
      new URL('/graphql', graphOrigin),
      'POST',
      context,
      JSON.stringify({ query: trackQueries[d.kind], variables }),
    );

    return jsonResult(response, context);
  }

  async function readApi(command, context) {
    const response = await fetchProtected(valid.readUrl(command.url), 'GET', context);
    return jsonResult(response, context);
  }

  /** Stream bounded batches while rejecting loops and foreign pagination targets. */
  async function likedIds(command, context) {
    const url = new URL('/me/track_likes/ids?limit=200&linked_partitioning=1', apiOrigin);
    let target = url,
      count = 0,
      pages = 0;
    const seen = new Set();
    while (target) {
      if (
        ++pages > 1000 ||
        target.origin !== apiOrigin ||
        target.pathname !== '/me/track_likes/ids' ||
        target.username ||
        target.password ||
        seen.has(target.href)
      )
        throw new Error('invalid-pagination');
      seen.add(target.href);
      const response = await fetchProtected(target, 'GET', context);
      if (!response.ok) {
        return response.status;
      }
      const { json: body } = await readJson(response, context);
      const values = Array.isArray(body) ? body : body.collection;
      if (!Array.isArray(values)) throw new Error('invalid-ids');
      let batch = [];
      for (const value of values) {
        const id =
          typeof value === 'number'
            ? value
            : typeof value === 'string' && /^\d+$/.test(value)
              ? Number(value)
              : 0;
        if (!Number.isSafeInteger(id) || id <= 0) continue;
        if (++count > 100000) throw new Error('too-many-ids');
        batch.push(id);
        if (batch.length === 200) {
          send({ kind: 'ids', request_id: command.id, ids: batch });
          batch = [];
        }
      }
      if (batch.length) send({ kind: 'ids', request_id: command.id, ids: batch });
      target = !Array.isArray(body) && body.next_href ? new URL(body.next_href) : null;
    }

    return 200;
  }

  async function trackAction(command, context) {
    const repost = command.operation === 'repost';
    const path = repost
      ? `/me/track_reposts/${command.track_id}`
      : `/users/${command.user_id}/track_likes/${command.track_id}`;
    const enabled = repost ? command.reposted : command.liked;
    const response = await fetchProtected(new URL(path, apiOrigin), enabled ? 'PUT' : 'DELETE', context);
    return response.status;
  }

  const operations = new Map([
    ['me', { validate: () => true, run: (_, context) => verifyWebsiteProfile(context) }],
    ['liked-ids', { validate: () => true, run: likedIds }],
    ['api-get', { validate: (c) => valid.readUrl(c.url), run: readApi }],
    ['track-read', { validate: valid.trackRead, run: readTrack }],
    ['like', { validate: valid.like, run: trackAction }],
    ['repost', { validate: valid.repost, run: trackAction }],
    ['play-history', { validate: valid.history, run: recordPlay }],
    ['follow', { validate: valid.follow, run: follow }],
    ['follow-signature', { validate: valid.followSignature, run: signFollow }],
    ['playlist-like', { validate: valid.playlistLike, run: playlistAction }],
    ['playlist-repost', { validate: valid.playlistRepost, run: playlistAction }],
    ['playlist-add', { validate: valid.playlistAdd, run: addToPlaylist }],
    ['playlist-edit', { validate: valid.playlistEdit, run: editPlaylist }],
    ['playlist-create', { validate: valid.playlistCreate, run: createPlaylist }],
    ['comment-write', { validate: valid.commentWrite, run: writeComment }],
    ['chat', { validate: valid.chat, run: chat }],
  ]);
  return (command) => {
    const operation = operations.get(command.operation);
    return operation?.validate(command) ? operation.run : null;
  };
}
