// Resolve the upload form's server actions from this deployment. Never execute
// downloaded scripts, accept action IDs from callers, or replay a creation.
function createStudioUpload({ verifyWebsiteProfile, websiteOAuthToken, account, sendJson }) {
  const page = '/n/upload?crossfade=true&v2_layout=true&embedded=crossfade&theme=dark';
  const assets = 'https://assets.web.soundcloud.cloud/_next/static/chunks/';
  const names = { policy: 'createUploadPolicyAction', artwork: 'uploadImageToS3',
    track: 'createTrackAction', album: 'createAlbumAction', ep: 'createAlbumAction' };
  let actions;

  async function discover(signal) {
    const response = await window.fetch(page, { credentials: 'same-origin', redirect: 'error', signal });
    if (!response.ok) throw new Error('upload-page');
    const html = await response.text();
    const urls = [...new Set([...html.matchAll(/<script\b[^>]*\bsrc="([^"]+)"/g)].map(m => m[1])
      .filter(url => url.startsWith(assets) && /^[\w.-]+\.js(?:\?dpl=[\w-]+)?$/.test(url.slice(assets.length))))];
    if (!urls.length || urls.length > 160) throw new Error('upload-assets');
    const found = new Map(), loaders = new Map();
    let uploadModule;
    async function read(url) {
      const file = await window.fetch(url, { credentials: 'omit', redirect: 'error', signal });
      if (!file.ok) return;
      const text = await file.text();
      for (const [, id, name] of text.matchAll(/createServerReference\)?\(\s*"([a-f0-9]{32,64})"[^)]{0,240}?"(\w+)"\s*\)/g))
        if (Object.values(names).includes(name)) found.set(name, id);
      const lazy = /\buploadTrackFn\s*:\s*\w+\s*\}\s*=\s*await\s+\w+\.A\((\d+)\)/.exec(text);
      if (lazy) uploadModule = lazy[1];
      for (const [, id, files] of text.matchAll(/,(\d+),\w+=>\{\w+\.v\(\w+=>Promise\.all\(\[([^\]]{1,8192})\]/g))
        loaders.set(id, [...files.matchAll(/"static\/chunks\/([\w.-]+\.js)"/g)].map(m => assets + m[1] + new URL(url).search));
    }
    const queue = urls.slice();
    await Promise.all(Array.from({ length: 5 }, async () => {
      while (queue.length) {
        if (found.has(names.track) && found.has(names.artwork) && found.has(names.album) &&
            (found.has(names.policy) || loaders.get(uploadModule)?.length)) break;
        await read(queue.pop());
      }
    }));
    if (!found.has(names.policy))
      for (const url of loaders.get(uploadModule) || []) {
        await read(url);
        if (found.has(names.policy)) break;
      }
    if (!found.has(names.policy) || !found.has(names.track) || !found.has(names.album)) throw new Error('upload-version');
    return { found, deployment: new URL(urls[0]).searchParams.get('dpl') };
  }

  // Read only the action result referenced by the Flight envelope. Router
  // patches and error records are not success responses.
  function flightRows(text) {
    // Flight sends long strings (including some signed URLs) as UTF-8 byte
    // ranges, with no newline between the end of the string and the next row.
    const rows = new Map(), data = new TextEncoder().encode(text), decoder = new TextDecoder();
    let start = 0;
    while (start < data.length) {
      const colon = data.indexOf(58, start);
      if (colon < 0 || colon - start > 8) throw new Error('upload-row');
      const id = decoder.decode(data.subarray(start, colon));
      start = colon + 1;
      if (data[start] === 84) { // T
        const comma = data.indexOf(44, start);
        const length = parseInt(decoder.decode(data.subarray(start + 1, comma)), 16);
        start = comma + 1;
        if (comma < 0 || !Number.isSafeInteger(length) || length < 0 || start + length > data.length)
          throw new Error('upload-text');
        rows.set(id, decoder.decode(data.subarray(start, start + length)));
        start += length;
      } else {
        const newline = data.indexOf(10, start);
        const end = newline < 0 ? data.length : newline;
        const row = decoder.decode(data.subarray(start, end));
        if (/^[{["]/.test(row)) rows.set(id, JSON.parse(row));
        start = end + 1;
      }
    }
    return rows;
  }

  function result(text) {
    const rows = flightRows(text);
    function unpack(value, depth = 0) {
      if (depth > 12) throw new Error('upload-result');
      if (typeof value === 'string') {
        if (value.startsWith('$$')) return value.slice(1);
        const ref = /^\$@?([\da-f]+)$/.exec(value);
        return ref ? unpack(rows.get(ref[1]), depth + 1) : value;
      }
      if (Array.isArray(value)) return value.map(x => unpack(x, depth + 1));
      if (value && typeof value === 'object')
        return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, unpack(v, depth + 1)]));
      return value;
    }
    return unpack(rows.get('0')?.a);
  }

  function args(step) {
    if (step.kind === 'policy') return [step.name, step.bytes, step.mime];
    if (step.kind === 'artwork') return ['data:image/png;base64,' + step.artwork];
    const m = step.metadata;
    if (typeof m.private !== 'boolean') throw new Error('upload-privacy');
    const tags = [...m.tags.matchAll(/"([^"]+)"|[^\s,"]+/g)].map(x => x[1] || x[0]);
    const common = { title: m.title, genre: m.genre, description: m.description, permalink: '',
      labelName: m.label, license: m.license, purchaseUrl: m.purchase_url || null, releaseDate: null };
    if (step.kind === 'track') {
      const trackInput = { ...common, originalFilename: step.name, tagList: tags,
        shareAccess: m.private ? 'PRIVATE' : 'PUBLIC', publisherMetadata: {
          artist: m.artist, explicit: m.explicit, publisher: m.publisher || null, isrc: m.isrc || null,
          writerComposer: m.composer || null, pLine: null, iswc: null, releaseTitle: null, containsMusic: null },
        snippetPresets: { startSeconds: 0, endSeconds: m.preview_seconds },
        purchaseTitle: null, firstFansPreEnrollment: 'NOT_ENROLLED', downloadable: false,
        apiStreamable: true, feedable: true, embeddable: true, commentable: true, revealComments: true, revealStats: true };
      if (m.artwork_url) trackInput.s3ArtworkUrl = m.artwork_url;
      return [{ uid: step.uid, trackInput }];
    }
    const createPlaylist = { ...common, public: !m.private, setType: step.kind.toUpperCase(),
      tagList: tags.join(','), tracks: { urns: step.urns } };
    if (m.artwork_url) createPlaylist.artworkUrl = m.artwork_url;
    return [{ createPlaylist }];
  }

  return async function upload(command, context) {
    const step = command.studio, signal = context.controller.signal;
    if (!actions) actions = await discover(signal);
    const action = actions.found.get(names[step.kind]);
    if (!action) throw new Error('upload-action');
    // Server actions use the site's cookies. Confirm that the live cookie
    // belongs to the account that prepared the draft immediately before POST.
    const profile = await verifyWebsiteProfile(context);
    if (profile.user?.id !== command.user_id || websiteOAuthToken() !== account.access_token)
      throw new Error('upload-account');
    const body = JSON.stringify(args(step), (_, x) => typeof x === 'string' && x.startsWith('$') ? '$' + x : x);
    const headers = { Accept: 'text/x-component', 'Next-Action': action, 'Content-Type': 'text/plain;charset=UTF-8' };
    if (actions.deployment) headers['x-deployment-id'] = actions.deployment;
    const response = await window.fetch(page, { method: 'POST', credentials: 'same-origin', redirect: 'error', signal, headers, body });
    if (!response.ok) {
      if (response.status === 404) actions = null;
      return response.status;
    }
    const value = result(await response.text());
    if (!value || value.noAnswer || value.invalidActionInput) throw new Error('upload-response');
    let reply;
    if (step.kind === 'policy') reply = { uid: value.uid, url: value.url, method: value.method, headers: value.headers };
    else if (step.kind === 'artwork') reply = { url: value.value };
    else reply = { urn: value.urn };
    sendJson(context.id, JSON.stringify(reply));
    return 200;
  };
}
