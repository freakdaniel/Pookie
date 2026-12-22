/**
 * The native planner validates the models. The page independently limits
 * destinations, verbs and GraphQL documents before attaching credentials.
 * @param {string} apiOrigin Origin used for validated API routes in this WebView.
 */
function createValidators(apiOrigin) {
  const id = (value) => Number.isSafeInteger(value) && value > 0;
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

  const actions = new Map([
    ['like', /^\/users\/[1-9]\d*\/track_likes\/[1-9]\d*$/],
    ['playlist-like', /^\/users\/[1-9]\d*\/playlist_likes\/[1-9]\d*$/],
    ['repost', /^\/me\/track_reposts\/[1-9]\d*$/],
    ['playlist-repost', /^\/me\/playlist_reposts\/[1-9]\d*$/],
  ]);

  function action(command) {
    return (
      ['PUT', 'DELETE'].includes(command.method) &&
      typeof command.path === 'string' &&
      actions.get(command.operation)?.test(command.path)
    );
  }

  function chat(command) {
    if (!id(command.user_id) || typeof command.path !== 'string') return false;
    const prefix = `/users/${command.user_id}/conversations`;
    if (!command.path.startsWith(prefix)) return false;
    const suffix = command.path.slice(prefix.length);
    switch (command.kind) {
      case 'list':
        return command.method === 'GET' && /^(?:\?[^#]*)?$/.test(suffix);
      case 'thread':
        return command.method === 'GET' && /^\/[1-9]\d*\/messages(?:\?[^#]*)?$/.test(suffix);
      case 'send':
        return command.method === 'POST' && /^\/[1-9]\d*$/.test(suffix) && typeof command.body === 'string';
      case 'read':
        return command.method === 'PUT' && /^\/[1-9]\d*$/.test(suffix) && command.body === 'read=true';
      default:
        return false;
    }
  }

  function graph(body, documents) {
    try {
      return typeof body === 'string' && Object.values(documents).includes(JSON.parse(body).query);
    } catch {
      return false;
    }
  }

  return { validSession, readUrl, action, chat, graph, id };
}
