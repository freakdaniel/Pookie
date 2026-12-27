'use strict';

// Installed only in Pookie's own WebView. The website's tag handles its checks.
(() => {
  const siteOrigin = __POOKIE_SITE_ORIGIN__;
  const apiOrigin = __POOKIE_API_ORIGIN__;
  const graphOrigin = __POOKIE_GRAPH_ORIGIN__;
  const sessionRefreshUrl = `${siteOrigin}/api/refresh-token`;
  const trackQueries = {
    comments: __POOKIE_TRACK_COMMENTS__,
    replies: __POOKIE_TRACK_REPLIES__,
    sidebar: __POOKIE_TRACK_SIDEBAR__,
    quality: __POOKIE_TRACK_QUALITY__,
  };
  const commentQueries = { create: __POOKIE_COMMENT_CREATE__, delete: __POOKIE_COMMENT_DELETE__ };
  if (location.origin !== siteOrigin || window !== window.top || window.__pookieBrowserRequests) return;
  window.__pookieBrowserRequests = true;
  const account = __POOKIE_ACCOUNT__;
  const identity = { userId: 0 };
  const dispatchKey = __POOKIE_DISPATCH_KEY__;
  const createValidators = __POOKIE_VALIDATORS__;
  const createStudioUpload = __POOKIE_STUDIO__;
  const createOperations = __POOKIE_OPERATIONS__;
  const validators = createValidators(apiOrigin);

  /**
   * @typedef {object} BrowserCommand
   * @property {string} id Correlates streamed events and the final reply.
   * @property {string} operation Selects a single payload and handler.
   * @property {number} [user_id]
   * @property {number} [track_id]
   * @property {number} [artist_id]
   * @property {number} [playlist_id]
   * @property {boolean} write Native cancellation policy for this operation.
   * @property {string} [method] Verb selected by the native planner.
   * @property {string} [path] Relative route checked against the page allowlist.
   * @property {string} [kind] Chat or playlist operation.
   * @property {string} [body] Serialized request body, excluding browser credentials.
   * @property {string} [artwork] JPEG converted to multipart by the browser.
   * @property {AudioCommand} [audio]
   * @property {object} [session]
   * @property {string} [url] Only allowed for api-get.
   */

  /**
   * @typedef {object} RequestContext
   * @property {string} id
   * @property {string} operation
   * @property {AbortController} controller Aborts in-flight reads.
   * @property {Promise<never>} cancelled Interrupts readiness and challenge waits.
   * @property {function(Error):void} rejectCancel
   * @property {number} fetchNumber Monotonic within a command, including retries after 401.
   * @property {boolean} write
   * @property {boolean} [authChecked] Limits profile recovery to once per command.
   * @property {boolean} [sessionRejected]
   * @property {object} [refreshed]
   */

  // A refreshed website token replaces the exported snapshot without reloading the page.
  window.__pookieUpdateSession = (next) => {
    if (next.access_token !== account.access_token) identity.userId = 0;
    Object.assign(account, next);
  };
  // Website storage belongs to the browser and the site's tag. A token exported
  // to .NET is NOT a cookie: restoring it loses expiry/domain/context and can
  // revive a rejected session. Never write it back into cookie/localStorage.
  const post = window.__pookiePost;
  if (typeof post !== 'function') return;
  /**
   * @typedef {object} BrowserEvent
   * @property {string} kind Session notification, trace, streamed data or completion.
   * @property {string} [request_id] Absent for page-wide notifications.
   * @property {number} [status] HTTP status or zero if no response was received.
   * @property {boolean} [interactive] Whether the host should reveal the website.
   * @property {string} [challenge_type] Category reported by the website.
   * @property {string} [data_dome_client_id] Updated browser protection session.
   * @property {object} [trace] Timing and attempt metadata for request diagnostics.
   * @property {object} [audio] Playback state for the current track.
   * @property {number[]} [ids] Ordered batch of track IDs.
   * @property {string} [chunk] JSON fragment, at most 1024 UTF-16 code units.
   * @property {number} [chunk_index] Starts at zero for each command.
   * @property {object} [user] Profile returned by the website.
   * @property {object} [session] Updated snapshot for the verified user.
   * @property {boolean} [session_rejected] Definitive rejection after profile verification.
   */
  /** @param {BrowserEvent} data Host event. */
  const send = (data) => {
    const context = data.kind === 'complete' ? active.get(data.request_id) : null;
    if (context?.refreshed) Object.assign(data, context.refreshed);
    if (context?.sessionRejected && data.status === 401) data.session_rejected = true;
    post({ id: 'pookie:web-api', version: 1, data });
  };
  let lastProtection = '';
  function persistProtection() {
    try {
      const name = window.dataDomeOptions?.ddCookieSessionName || 'ddSession_datadome';
      const cookie = document.cookie
        .split(';')
        .map((value) => value.trim())
        .find((value) => value.startsWith('datadome='));
      const value = window.localStorage.getItem(name) || (cookie ? decodeURIComponent(cookie.slice(9)) : '');
      if (/^[A-Za-z0-9._~+/%=-]{1,4096}$/.test(value) && value !== lastProtection) {
        lastProtection = value;
        send({ kind: 'protection-session', data_dome_client_id: value });
      }
    } catch {
      /* A storage failure must not interrupt website requests. */
    }
  }
  // Rotation can happen without a visible challenge, including while the website is idle.
  let tagReady = window.__pookieTagReady === true;
  let protectionReady = window.__pookieProtectionReady === true;
  let readySent = false;
  let blocked = false;
  let releaseReady, rejectReady;
  const ready = new Promise((resolve, reject) => {
    releaseReady = resolve;
    rejectReady = reject;
  });
  ready.catch(() => {});
  let queue = Promise.resolve();
  const active = new Map();
  let challenge = null;
  let challengeType = 'unknown';
  let generation = 0;

  function checking(event) {
    if (blocked) return;
    const value = event.detail?.challengeType;
    const type = ['device_check', 'device_check_invisible_mode', 'block', 'hard_block'].includes(value)
      ? value
      : 'unknown';
    challengeType = type;
    if (type === 'hard_block' || event.detail?.responseType === 'hardblock') {
      blocked = true;
      const error = new Error('site-blocked');
      const pending = challenge;
      challenge = null;
      pending?.reject(error);
      rejectReady(error);
      send({ kind: 'blocked', interactive: true, challenge_type: 'hard_block' });
      return;
    }
    if (!challenge) {
      let resolve, reject;
      const promise = new Promise((yes, no) => {
        resolve = yes;
        reject = no;
      });
      promise.catch(() => {});
      challenge = { promise, resolve, reject };
    }
    send({
      kind: 'checking',
      interactive: type !== 'device_check' && type !== 'device_check_invisible_mode',
      challenge_type: type,
    });
  }
  window.addEventListener('dd_ready', () => {
    tagReady = true;
    announceReady();
  });
  window.addEventListener('dd_post_done', () => {
    protectionReady = true;
    persistProtection();
    announceReady();
  });
  window.addEventListener('load', announceReady);
  window.addEventListener('dd_blocked', checking);
  window.addEventListener('dd_response_displayed', checking);
  window.addEventListener('dd_response_passed', (event) => {
    if (blocked) {
      send({ kind: 'pass-ignored', challenge_type: 'hard_block' });
      return;
    }
    protectionReady = true;
    generation++;
    const pending = challenge;
    challenge = null;
    pending?.resolve();
    persistProtection();
    setTimeout(persistProtection, 0);
    const type = event.detail?.challengeType;
    send({
      kind: 'passed',
      challenge_type: ['device_check', 'device_check_invisible_mode', 'block', 'hard_block'].includes(type)
        ? type
        : challengeType,
    });
    challengeType = 'unknown';
    announceReady();
  });
  window.addEventListener('dd_response_error', () => {
    if (blocked) return;
    const pending = challenge;
    challenge = null;
    pending?.reject(new Error('challenge-error'));
    send({ kind: 'challenge-error', challenge_type: challengeType });
    challengeType = 'unknown';
  });
  window.addEventListener('dd_response_unload', () => {
    if (blocked) return;
    if (!challenge) return;
    const pending = challenge;
    challenge = null;
    pending.reject(new Error('challenge-closed'));
    send({ kind: 'challenge-error', challenge_type: challengeType });
    challengeType = 'unknown';
  });

  function hasBrowserSession() {
    try {
      return Boolean(
        window.localStorage.getItem(window.dataDomeOptions?.ddCookieSessionName || 'ddSession_datadome') ||
        document.cookie.split(';').some((value) => value.trim().startsWith('datadome=')),
      );
    } catch {
      return document.cookie.includes('datadome=');
    }
  }
  function announceReady() {
    // An initial navigation block may precede installation of our event hooks.
    // Preserve the native host's visible failure behavior before waiting on the tag.
    if (
      !blocked &&
      /Доступ (временно )?ограничен|Access (temporarily )?restricted/i.test(
        document.title + ' ' + (document.body?.innerText || ''),
      )
    ) {
      checking({ detail: { challengeType: 'hard_block' } });
      return;
    }
    // dd_ready only means the tag loaded, not that its initial payload returned.
    // For late injection, resource timing can witness the site's completed POST.
    if (!protectionReady) {
      try {
        const endpoint = new URL(
          window.dataDomeOptions?.endpoint || window.ddoptions?.endpoint || 'https://dwt.soundcloud.com/js/',
        );
        protectionReady =
          window.performance
            ?.getEntriesByType('resource')
            .some(
              (entry) =>
                ['xmlhttprequest', 'fetch'].includes(entry.initiatorType) &&
                entry.responseEnd > 0 &&
                (!entry.responseStatus || (entry.responseStatus >= 200 && entry.responseStatus < 300)) &&
                new URL(entry.name).origin === endpoint.origin &&
                new URL(entry.name).pathname === endpoint.pathname,
            ) || false;
      } catch {}
    }
    if (
      readySent ||
      blocked ||
      challenge ||
      !protectionReady ||
      document.readyState !== 'complete' ||
      !hasBrowserSession() ||
      !(tagReady || (window.ddSbh && window.dataDomeOptions))
    )
      return;
    readySent = true;
    persistProtection();
    releaseReady();
    send({ kind: 'ready' });
  }
  announceReady();
  const readyTimer = setInterval(() => {
    announceReady();
    if (readySent) clearInterval(readyTimer);
  }, 250);
  setInterval(persistProtection, 500);

  function wait(promise, context) {
    return Promise.race([promise, context.cancelled]);
  }
  function checkCancelled(context) {
    if (context.controller.signal.aborted) throw new Error('cancelled');
  }

  function trace(context, stage, method, fetchNumber, attempt = 0, status = 0, reason = 'none') {
    send({
      kind: 'request-trace',
      request_id: context.id,
      status,
      trace: {
        stage,
        method,
        fetch_number: fetchNumber,
        attempt,
        generation,
        challenge_active: Boolean(challenge),
        has_protection: hasBrowserSession(),
        reason,
      },
    });
  }

  /**
   * Retry a rejected request once if profile verification changes the session.
   * @param {URL} url
   * @param {string} method
   * @param {RequestContext} context
   * @param {string|FormData|((token: string) => string)} [body]
   * @param {true|false|'rejected-only'} [replay] Only true allows a fetch failure to be retried
   * during a challenge. 'rejected-only' requires an explicit 403. False disables both.
   * @param {string|null} [contentType] Null lets the browser set a multipart boundary.
   * @returns {Promise<Response>}
   */
  async function fetchProtected(url, method, context, body, replay = true, contentType = 'application/json') {
    const token = account.access_token;
    const response = await fetchWithProtection(url, method, context, body, replay, contentType, token);
    if (response.status !== 401 || !account.verified_user_id || context.authChecked) return response;
    context.authChecked = true;
    await verifyWebsiteProfile(context);
    if (token === account.access_token) return response;
    // Retry only the rejected HTTP request. Earlier steps in the command may
    // already have succeeded, and a network error does not justify replay.
    return fetchWithProtection(url, method, context, body, replay, contentType, account.access_token);
  }

  /** Build a fresh set of options for each attempt, including a possible token refresh.
   * @returns {RequestInit}
   */
  function requestOptions(url, method, context, body, contentType, accessToken, sessionRefresh) {
    const options = { method, redirect: 'error', signal: context.controller.signal };
    const history = url.origin === apiOrigin && url.pathname.startsWith('/me/play-history');
    const profile = url.origin === apiOrigin && url.pathname === '/me';
    if (method === 'GET' && (context.operation === 'chat' || profile || history)) options.cache = 'no-store';
    if (body) options.body = typeof body === 'function' ? body(accessToken) : body;
    if (sessionRefresh || history) options.credentials = 'include';
    if (sessionRefresh) return options;

    const headers = {
      Authorization: `OAuth ${accessToken}`,
      Accept: 'application/json, text/javascript, */*; q=0.1',
    };
    if (body && contentType) headers['Content-Type'] = contentType;
    // REST preflights reject this header even if the fixture shares the GraphQL origin.
    if (body && url.origin === graphOrigin && url.pathname === '/graphql') {
      headers['apollographql-client-name'] = 'webi';
    }
    options.headers = headers;
    return options;
  }

  async function fetchWithProtection(url, method, context, body, replay, contentType, accessToken) {
    const sessionRefresh = url.href === sessionRefreshUrl && method === 'POST';
    const fetchNumber = ++context.fetchNumber;
    checkCancelled(context);
    if (!readySent) trace(context, 'wait-ready', method, fetchNumber);
    await wait(ready, context);
    if (blocked) throw new Error('site-blocked');
    if (challenge) {
      trace(context, 'wait-check', method, fetchNumber);
      await wait(challenge.promise, context);
    }
    if (!sessionRefresh) {
      url.searchParams.set('client_id', account.client_id);
      const version = window.__sc_version || account.app_version;
      if (version) url.searchParams.set('app_version', version);
      const locale = document.documentElement.lang || account.app_locale;
      if (locale) url.searchParams.set('app_locale', locale);
    }
    const initialGeneration = generation;
    for (let attempt = 0; attempt < 2; attempt++) {
      checkCancelled(context);
      if (blocked) throw new Error('site-blocked');
      let response;
      trace(context, 'send', method, fetchNumber, attempt + 1);
      try {
        // Use the live fetch intercepted by the website's DataDome tag, not .NET HTTP or a saved cookie.
        const options = requestOptions(url, method, context, body, contentType, accessToken, sessionRefresh);
        response = await wait(window.fetch(url.href, options), context);
      } catch (error) {
        trace(context, 'fetch-error', method, fetchNumber, attempt + 1);
        checkCancelled(context);
        if (blocked) throw new Error('site-blocked');
        // The tag can abort Fetch while its challenge remains active.
        if (replay === true && attempt === 0 && (challenge || generation !== initialGeneration)) {
          trace(context, 'retry', method, fetchNumber, attempt + 1, 0, 'challenge-fetch-error');
          if (challenge) await wait(challenge.promise, context);
          continue;
        }
        throw error;
      }
      trace(context, 'response', method, fetchNumber, attempt + 1, response.status);
      if (blocked) throw new Error('site-blocked');
      if (
        replay &&
        response.status === 403 &&
        attempt === 0 &&
        (challenge || generation !== initialGeneration)
      ) {
        trace(context, 'retry', method, fetchNumber, attempt + 1, response.status, 'challenge-response');
        if (challenge) await wait(challenge.promise, context);
        continue;
      }
      persistProtection();
      return response;
    }
  }

  function websiteOAuthToken() {
    try {
      const cookie = document.cookie
        .split(';')
        .map((value) => value.trim())
        .find((value) => value.startsWith('oauth_token='));
      const token = cookie && decodeURIComponent(cookie.slice('oauth_token='.length));
      return token && /^[A-Za-z0-9._-]{1,4096}$/.test(token) ? token : null;
    } catch {
      return null;
    }
  }

  /**
   * Read /me when the page opens, even if a cached profile is available.
   * A refreshed session must still resolve to the original user.
   * @param {RequestContext} context
   * @returns {Promise<{status:number, user?:object}>}
   */
  async function verifyWebsiteProfile(context) {
    const expected = account.verified_user_id;
    const bound = Number.isSafeInteger(expected) && expected > 0;
    const readProfile = (token) =>
      fetchWithProtection(new URL('/me', apiOrigin), 'GET', context, undefined, true, undefined, token);
    let token = (bound && websiteOAuthToken()) || account.access_token;
    let response = await readProfile(token);
    if (response.status === 401 && bound) {
      let updated = websiteOAuthToken();
      if (!updated || updated === token) {
        const status = await refreshWebsiteCookie(context);
        updated = websiteOAuthToken();
        if (!updated || updated === token) {
          if (status === 401 || (status === 400 && !updated)) context.sessionRejected = true;
          else if (status && status !== 400 && (status < 200 || status >= 300))
            response = { status, ok: false };
        }
      }
      if (updated && updated !== token) {
        token = updated;
        response = await readProfile(token);
      }
    }
    if (!response.ok) return { status: response.status };
    const { json: user } = await readJson(response, context);
    if (!Number.isSafeInteger(user?.id) || user.id <= 0) return { status: 0 };
    if (bound && expected !== user.id) {
      context.sessionRejected = true;
      return { status: 401 };
    }
    identity.userId = account.verified_user_id = user.id;
    const profile = { id: user.id, username: user.username, avatar_url: user.avatar_url };
    const plan = user.consumer_subscription?.product?.id;
    if (typeof plan === 'string') profile.consumer_subscription = { product: { id: plan } };
    if (token !== account.access_token) {
      account.access_token = token;
      context.refreshed = { user: profile, session: { ...account, data_dome_client_id: null } };
    }
    return { status: response.status, user: profile };
  }

  async function readJson(response, context) {
    const maxBytes = 2 * 1024 * 1024;
    let text;
    if (response.body?.getReader) {
      const reader = response.body.getReader(),
        decoder = new TextDecoder();
      let bytes = 0;
      const parts = [];
      try {
        while (true) {
          const { done, value } = await wait(reader.read(), context);
          if (done) break;
          bytes += value.byteLength;
          if (bytes > maxBytes) throw new Error('response-too-large');
          parts.push(decoder.decode(value, { stream: true }));
        }
        parts.push(decoder.decode());
        text = parts.join('');
      } catch (error) {
        await reader.cancel().catch(() => {});
        throw error;
      } finally {
        reader.releaseLock();
      }
    } else {
      text = await wait(response.text(), context);
      if (new TextEncoder().encode(text).byteLength > maxBytes) throw new Error('response-too-large');
    }
    checkCancelled(context);
    return { text, json: JSON.parse(text) };
  }

  let siteModules;
  function getSiteModules() {
    if (!siteModules && window.webpackJsonp?.push) {
      const moduleId = 'pookie-site-bridge';
      window.webpackJsonp.push([
        [moduleId],
        {
          [moduleId]: (_module, _exports, require) => {
            siteModules = require;
          },
        },
        [[moduleId]],
      ]);
    }
    return siteModules?.m ? siteModules : null;
  }

  async function refreshWebsiteCookie(context) {
    let manager;
    if (websiteOAuthToken()) {
      try {
        const modules = getSiteModules();
        const entry =
          modules &&
          Object.entries(modules.m).find(([, factory]) => {
            const source = factory.toString();
            return source.includes('getTokenExpiryManager') && source.includes('tokenRefreshProxyWebi');
          });
        manager = entry && modules(entry[0]).getTokenExpiryManager();
      } catch {
        /* The site's bundle layout can change. */
      }
    }
    checkCancelled(context);
    if (typeof manager?.waitOrRefreshToken === 'function') {
      // Join the site's refresh lock so the browser never races its own cookie rotation.
      return (await wait(manager.waitOrRefreshToken(), context)) ? 204 : 0;
    }
    // Same cookie-only request as the site. Never replay a refresh POST.
    const refresh = await fetchWithProtection(new URL(sessionRefreshUrl), 'POST', context, undefined, false);
    return refresh.status;
  }

  // Use SoundCloud's live signing helper for its own follow endpoint. No copied
  // signature secret or stale browser identity is stored in the desktop app.
  function followSignature(userId, artistId) {
    const require = getSiteModules();
    if (!require) throw new Error('website-follow-helper-unavailable');
    const modules = Object.entries(require.m);
    const signer = modules.find(([, factory]) =>
      factory.toString().includes('__FOLLOWS_SIGNATURE_VERSION__'),
    );
    const secret = modules.find(
      ([, factory]) =>
        factory.toString().includes('__FOLLOWS_SIGNATURE_SECRET__') &&
        !factory.toString().includes('getCreateEndpointQueryParams'),
    );
    if (!signer || !secret) throw new Error('website-follow-helper-unavailable');
    return require(signer[0]).sign(
      userId,
      artistId,
      account.client_id,
      require(secret[0]).__FOLLOWS_SIGNATURE_SECRET__,
    );
  }

  /** Send ordered UTF-16 chunks without separating a surrogate pair.
   * @param {string} requestId
   * @param {string} text Serialized JSON or a media manifest.
   * @param {boolean} [snapshot] Route intermediate data only to the native planner.
   */
  function sendJson(requestId, text, snapshot = false) {
    const chunkSize = 1024;
    for (let start = 0, index = 0; start < text.length;) {
      let end = Math.min(start + chunkSize, text.length);
      if (end < text.length && /[\uD800-\uDBFF]/.test(text[end - 1])) end--;
      send({
        kind: snapshot ? (end === text.length ? 'snapshot-end' : 'snapshot-chunk') : 'json-chunk',
        request_id: requestId,
        chunk_index: index++,
        chunk: text.slice(start, end),
      });
      start = end;
    }
  }

  // Audio startup may overlap a queued API mutation. A native reply must match
  // both this page and the command still waiting for that particular snapshot.
  const snapshots = new Map();
  window.__pookiePrepared = (id, accepted, body, key) => {
    if (key !== dispatchKey) return;
    const pending = snapshots.get(id);
    if (!pending) return;
    if (accepted) pending.resolve(body);
    else pending.reject(new Error('snapshot-rejected'));
  };

  /**
   * Submit a bounded snapshot without releasing the command's queue slot.
   * @param {string} id Native request ID, distinct from the playback ID.
   * @param {string} text Playlist or track metadata, or the HLS manifest.
   * @param {AbortSignal} signal
   * @returns {Promise<string|null>} Prepared JSON, or null for a bodyless operation.
   */
  async function prepareSnapshot(id, text, signal) {
    if (signal.aborted || !text || text.length > 2 * 1024 * 1024 || snapshots.has(id))
      throw new Error('invalid-snapshot');
    const pending = {};
    const abort = () => pending.reject(new Error('snapshot-interrupted'));
    const timer = setTimeout(abort, 30000);
    try {
      return await new Promise((resolve, reject) => {
        Object.assign(pending, { resolve, reject });
        snapshots.set(id, pending);
        signal.addEventListener('abort', abort, { once: true });
        sendJson(id, text, true);
      });
    } finally {
      clearTimeout(timer);
      signal.removeEventListener('abort', abort);
      snapshots.delete(id);
    }
  }

  const selectOperation = createOperations(validators, {
    studioUpload: createStudioUpload({ verifyWebsiteProfile, websiteOAuthToken, account, sendJson }),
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
  });

  /** @returns {RequestContext} Cancellation applies to the whole command, including queued waits. */
  function createContext(command) {
    let rejectCancel;
    const cancelled = new Promise((_, reject) => {
      rejectCancel = reject;
    });
    cancelled.catch(() => {});
    return {
      id: command.id,
      fetchNumber: 0,
      operation: command.operation,
      write: command.write,
      controller: new AbortController(),
      cancelled,
      rejectCancel,
    };
  }

  function cancelRequest(id) {
    window.__pookieAudioCancel?.(id);
    const context = active.get(id);
    // Writes are cancelled by terminating the worker, never replayed later.
    if (!context || context.write) return;
    context.controller.abort();
    context.rejectCancel(new Error('cancelled'));
  }

  /** Send exactly one completion after any streamed data, including on cancellation. */
  async function execute(command, context, run) {
    let result;
    try {
      checkCancelled(context);
      const response = await run(command, context);
      result = typeof response === 'number' ? { status: response } : response;
    } catch {
      result = { status: blocked ? 403 : 0 };
    }
    try {
      send({ kind: 'complete', request_id: command.id, ...result });
    } finally {
      active.delete(command.id);
    }
  }

  /**
   * @param {BrowserCommand} command Host message, validated before admission to the queue.
   * @param {string} key Supplied by the WebView host for this worker.
   */
  window.__pookieRequest = (command, key) => {
    if (key !== dispatchKey) return;
    if (!command || !/^[a-f0-9]{32}$/.test(command.id || '')) return;

    if (command.url != null && command.operation !== 'api-get') return;
    if (command.session != null && command.operation !== 'session-update') return;
    if (command.audio != null && command.operation !== 'audio') return;
    if (command.operation === 'session-update') {
      if (validators.validSession(command.session, account)) window.__pookieUpdateSession(command.session);
      return;
    }
    if (command.operation === 'audio') {
      if (window.__pookieAudioRequest) window.__pookieAudioRequest(command, send, prepareSnapshot);
      else send({ kind: 'complete', request_id: command.id, status: 0 });
      return;
    }
    if (command.operation === 'cancel') {
      cancelRequest(command.id);
      return;
    }

    if (active.has(command.id)) return;
    const run = selectOperation(command);
    if (!run) return;
    const context = createContext(command);
    active.set(command.id, context);
    // Keep requests ordered even when verification pauses a pending operation.
    queue = queue
      .then(() => execute(command, context, run))
      .catch(() => {
        /* A closed host must not stall later requests. */
      });
  };
})();
