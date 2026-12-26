/**
 * Only this table pairs a validator with a queued operation. Handlers return
 * the final status and may stream data first. The queue sends completion once.
 * @param {ReturnType<typeof createValidators>} valid
 * @param {object} services Shared transport, profile and site adapters.
 */
function createOperations(valid, services) {
  const {
    send,
    sendJson,
    prepareSnapshot,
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

  async function jsonResult(response, context) {
    if (response.ok) sendJson(context.id, (await readJson(response, context)).text);
    return response.status;
  }

  function prepareMutation(context, snapshot) {
    return prepareSnapshot(context.id, JSON.stringify(snapshot), context.controller.signal);
  }

  async function editPlaylist(command, context) {
    const { playlist_id, kind } = command;
    const path = `/playlists/${playlist_id}`;
    const read = () => fetchProtected(new URL(path + '?representation=full', apiOrigin), 'GET', context);
    const current = await read();
    if (!current.ok) return current.status;
    const { json: playlist } = await readJson(current, context);
    const { id, user, is_album, is_system_playlist, sharing, track_count, tracks } = playlist;
    let body = await prepareMutation(context, {
      id,
      user: { id: user?.id },
      is_album,
      is_system_playlist,
      sharing,
      track_count,
      tracks: Array.isArray(tracks) ? tracks.map((track) => ({ id: track?.id })) : null,
    });
    if (kind === 'add' && body === null) return 200;
    if (kind === 'artwork') {
      const bytes = Uint8Array.from(atob(command.artwork), (value) => value.charCodeAt(0));
      body = new FormData();
      body.append('playlist[artwork_data]', new Blob([bytes], { type: 'image/jpeg' }), 'artwork.jpg');
    }
    const reset = kind === 'reset-secret';
    const target = reset ? `/soundcloud:playlists:${playlist_id}/secret_token/reset` : path;
    const method = reset ? 'POST' : kind === 'delete' ? 'DELETE' : 'PUT';
    const response = await fetchProtected(
      new URL(target, apiOrigin),
      method,
      context,
      body,
      !reset,
      kind === 'artwork' ? null : 'application/json',
    );
    if (!response.ok || kind === 'delete' || kind === 'add') return response.status;
    const confirmed = await read();
    if (!confirmed.ok) return confirmed.status;
    const { text, json } = await readJson(confirmed, context);
    if (
      reset &&
      (json.sharing !== 'private' || !json.secret_token || json.secret_token === playlist.secret_token)
    )
      throw new Error('playlist-secret-unconfirmed');
    sendJson(command.id, text);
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

  /** Verify the account through the page, sharing its identity until a session change. */
  async function ensureIdentity(context, expected, fresh = false) {
    let userId = identity.userId;
    if (!userId || fresh) {
      const response = await fetchProtected(new URL('/me', apiOrigin), 'GET', context);
      if (!response.ok) return response.status;
      userId = (await readJson(response, context)).json.id;
      if (!valid.id(userId)) throw new Error('invalid-user');
      if (!fresh) identity.userId = userId;
    }
    if (expected && userId !== expected) throw new Error('account-mismatch');
    return 0;
  }

  async function chat(command, context) {
    const error = await ensureIdentity(context, command.user_id);
    if (error) return error;
    const { kind, method, body } = command;
    const url = new URL(command.path, apiOrigin);
    if (method === 'GET') {
      url.searchParams.set('limit', '30');
      url.searchParams.set('linked_partitioning', '1');
    }
    const response = await fetchProtected(
      url,
      method,
      context,
      body,
      kind === 'send' ? 'rejected-only' : true,
      kind === 'read' ? 'application/x-www-form-urlencoded; charset=UTF-8' : 'application/json',
    );
    if (kind !== 'read') return jsonResult(response, context);
    if (response.ok) sendJson(command.id, '{}');
    return response.status;
  }

  async function recordPlay(command, context) {
    const error = await ensureIdentity(context);
    if (error) return error;
    const metadata = await fetchProtected(new URL(`/tracks/${command.track_id}`, apiOrigin), 'GET', context);
    if (!metadata.ok) return metadata.status;
    const { id, user_id, user, duration, full_duration, track_authorization } = (
      await readJson(metadata, context)
    ).json;
    const event = JSON.parse(
      await prepareMutation(context, {
        id,
        user_id: user_id || user?.id,
        duration,
        full_duration,
        track_authorization,
      }),
    );
    if (command.operation === 'play-history') {
      const response = await fetchProtected(
        new URL('/me/play-history', apiOrigin),
        'POST',
        context,
        command.body,
        'rejected-only',
      );
      if (!response.ok) return response.status;
    }
    // Acknowledgement of the history entry does not confirm the separate audio event.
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
    const page = new URL(location.href);
    Object.assign(event.events[0].payload, {
      user: `soundcloud:users:${identity.userId}`,
      anonymous_id: anonymousId,
      session_id: playbackSessionId,
      url: page.origin + page.pathname,
      ts: Date.now(),
      app_version: window.__sc_version || account.app_version,
    });
    event.sent_at = new Date().toISOString();
    const played = await fetchProtected(
      new URL('/me', apiOrigin),
      'POST',
      context,
      (token) => JSON.stringify({ ...event, auth_token: token }),
      'rejected-only',
    );
    return played.status;
  }

  async function action(command, context) {
    return (await fetchProtected(new URL(command.path, apiOrigin), command.method, context)).status;
  }

  async function follow(command, context) {
    await wait(ready, context);
    const url = new URL(command.path, apiOrigin);
    if (command.method === 'POST')
      url.searchParams.set('signature', followSignature(command.user_id, command.artist_id));
    const response = await fetchProtected(url, command.method, context);
    return response.status;
  }

  async function createPlaylist(command, context) {
    const error = await ensureIdentity(context, command.user_id, true);
    if (error) return error;
    return jsonResult(
      await fetchProtected(new URL('/playlists', apiOrigin), 'POST', context, command.body),
      context,
    );
  }

  async function graph(command, context) {
    return jsonResult(
      await fetchProtected(new URL('/graphql', graphOrigin), 'POST', context, command.body),
      context,
    );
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

  const artist = (c) => valid.id(c.user_id) && valid.id(c.artist_id) && c.user_id !== c.artist_id;
  const playlist = (c) => valid.id(c.user_id) && valid.id(c.playlist_id);
  const operations = new Map([
    ['me', { validate: () => true, run: (_, context) => verifyWebsiteProfile(context) }],
    ['liked-ids', { validate: () => true, run: likedIds }],
    ['api-get', { validate: (c) => valid.readUrl(c.url), run: readApi }],
    ['studio-upload', { validate: c => c.write === true && valid.id(c.user_id) &&
      ['policy', 'artwork', 'track', 'album', 'ep'].includes(c.studio?.kind), run: services.studioUpload }],
    ['artist-insights', { validate: (c) => valid.graph(c.body, [__POOKIE_ARTIST_INSIGHTS__]), run: graph }],
    ['track-read', { validate: (c) => valid.graph(c.body, trackQueries), run: graph }],
    ['comment-write', { validate: (c) => valid.graph(c.body, commentQueries), run: graph }],
    ['chat', { validate: valid.chat, run: chat }],
    ['play-event', { validate: (c) => valid.id(c.track_id) && c.body == null, run: recordPlay }],
    [
      'play-history',
      { validate: (c) => valid.id(c.track_id) && typeof c.body === 'string', run: recordPlay },
    ],
    [
      'follow',
      {
        validate: (c) =>
          artist(c) && c.path === `/me/followings/${c.artist_id}` && ['POST', 'DELETE'].includes(c.method),
        run: follow,
      },
    ],
    ['follow-signature', { validate: artist, run: signFollow }],
    ['playlist-add', { validate: (c) => playlist(c) && c.kind === 'add', run: editPlaylist }],
    [
      'playlist-edit',
      {
        validate: (c) =>
          playlist(c) && ['update', 'delete', 'remove', 'artwork', 'reset-secret'].includes(c.kind),
        run: editPlaylist,
      },
    ],
    [
      'playlist-create',
      { validate: (c) => valid.id(c.user_id) && typeof c.body === 'string', run: createPlaylist },
    ],
  ]);
  return (command) => {
    if (valid.action(command)) return action;
    const operation = operations.get(command.operation);
    return operation?.validate(command) ? operation.run : null;
  };
}
