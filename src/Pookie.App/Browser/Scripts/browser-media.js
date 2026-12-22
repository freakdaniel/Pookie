/**
 * Loads manifests and encrypted segments for a playback instance. All work
 * observes that instance's abort signal, including retries and cache fills.
 */
function createMediaLoader() {
  /**
   * @typedef {object} MediaState
   * @property {AbortController} controller Shared with the playback queue.
   * @property {Promise<Cache|null>} mediaStore Null if the browser blocks storage.
   * @property {Set<number>} cachedSegments Segment indices available for seeking.
   * @property {Map<number, Promise<void>>} segmentJobs Pending writes keyed by segment index.
   * @property {{segments: Array<{url:string, start:number, duration:number}>}} [playlist]
   */
  const maxSegmentBytes = 16 * 1024 * 1024;

  function mediaUrl(value, base) {
    const url = new URL(value, base);
    if (
      url.protocol !== 'https:' ||
      (url.port && url.port !== '443') ||
      url.username ||
      url.password ||
      url.hash ||
      !(
        url.hostname === 'sndcdn.com' ||
        url.hostname.endsWith('.sndcdn.com') ||
        url.hostname === 'playback.media-streaming.soundcloud.cloud'
      )
    )
      throw new Error('playlist');
    return url.href;
  }

  /**
   * Retry transient errors until the playback instance is cancelled.
   * @param {string} url
   * @param {number} limit Maximum response size in bytes.
   * @param {MediaState} st
   * @returns {Promise<Uint8Array>}
   */
  async function bytes(url, limit, st) {
    let delay = 250;
    while (!st.controller.signal.aborted) {
      try {
        return await requestBytes(url, limit, st);
      } catch (error) {
        if (st.controller.signal.aborted || error.message === 'playlist' || error.retryable === false)
          throw error;
        await new Promise((resolve, reject) => {
          const cleanup = () => {
            clearTimeout(timer);
            st.controller.signal.removeEventListener('abort', abort);
            window.removeEventListener('online', finish);
          };
          const finish = () => {
            cleanup();
            resolve();
          };
          const abort = () => {
            cleanup();
            reject(new Error('closed'));
          };
          const timer = setTimeout(finish, delay);
          st.controller.signal.addEventListener('abort', abort, { once: true });
          window.addEventListener('online', finish, { once: true });
        });
        delay = Math.min(4000, delay * 2);
      }
    }
    throw new Error('closed');
  }
  async function requestBytes(url, limit, st) {
    if (st.controller.signal.aborted) throw new Error('closed');
    const timeout = new AbortController();
    const abort = () => timeout.abort();
    st.controller.signal.addEventListener('abort', abort, { once: true });
    const timer = setTimeout(abort, 15000);
    try {
      const response = await fetch(mediaUrl(url), {
        signal: timeout.signal,
        redirect: 'error',
        credentials: 'omit',
      });
      if (!response.ok) {
        const error = new Error('network');
        error.retryable = response.status === 408 || response.status === 429 || response.status >= 500;
        throw error;
      }
      if (!response.body) throw new Error('network');
      const reader = response.body.getReader(),
        parts = [];
      let length = 0;
      try {
        while (true) {
          const item = await reader.read();
          if (item.done) break;
          length += item.value.length;
          if (length > limit) {
            await reader.cancel();
            throw new Error('playlist');
          }
          parts.push(item.value);
        }
      } finally {
        reader.releaseLock();
      }
      const output = new Uint8Array(length);
      let offset = 0;
      for (const part of parts) {
        output.set(part, offset);
        offset += part.length;
      }
      return output;
    } finally {
      clearTimeout(timer);
      st.controller.signal.removeEventListener('abort', abort);
    }
  }
  async function cacheSegment(st, index) {
    const store = await st.mediaStore;
    if (!store || st.controller.signal.aborted) return;
    const url = st.playlist.segments[index].url;
    if (await store.match(url)) {
      st.cachedSegments.add(index);
      return;
    }
    if (!st.segmentJobs.has(index)) {
      const job = (async () => {
        const data = await bytes(url, maxSegmentBytes, st);
        if (st.controller.signal.aborted) throw new Error('closed');
        await store.put(url, new Response(data));
        st.cachedSegments.add(index);
      })();
      st.segmentJobs.set(index, job);
    }
    try {
      await st.segmentJobs.get(index);
    } finally {
      st.segmentJobs.delete(index);
    }
  }

  /**
   * Read a segment, sharing the in-flight download with the background cache.
   * @param {MediaState} st
   * @param {number} index Zero-based index in the current manifest.
   * @returns {Promise<Uint8Array>}
   */
  async function segmentBytes(st, index) {
    const store = await st.mediaStore;
    if (!store) return bytes(st.playlist.segments[index].url, maxSegmentBytes, st);
    try {
      await cacheSegment(st, index);
      const response = await store.match(st.playlist.segments[index].url);
      if (!response) throw new Error('network');
      return new Uint8Array(await response.arrayBuffer());
    } catch (error) {
      if (st.controller.signal.aborted) throw error;
      // Storage restrictions must not disable otherwise working playback.
      if (error.name === 'QuotaExceededError' || error.name === 'SecurityError')
        return bytes(st.playlist.segments[index].url, maxSegmentBytes, st);
      throw error;
    }
  }
  async function downloadTrack(st) {
    // Store encrypted media, never CDM keys or decrypted audio. MSE retains a
    // small playback window while this independent worker downloads to the end.
    if (!(await st.mediaStore)) return;
    for (let index = 0; index < st.playlist.segments.length && !st.controller.signal.aborted; index++) {
      await cacheSegment(st, index);
    }
  }
  return { mediaUrl, bytes, segmentBytes, downloadTrack };
}
