/**
 * Wire the preview iframe to the native host. Ignore late events from replaced frames.
 * @param {string} initialUrl
 * @param {number} height Logical player height in CSS pixels.
 * @param {string} nonce Correlates messages with the current preview.
 */
function connectPreview(initialUrl, height, nonce) {
  let frame = document.getElementById('player');
  const post = (kind, url) => {
    const text = JSON.stringify({ nonce, kind, url });
    if (window.chrome?.webview) window.chrome.webview.postMessage(text);
    else window.webkit?.messageHandlers?.pookie?.postMessage(text);
  };
  function fit() {
    const scale = Math.min(1, innerHeight / height);
    frame.style.width = innerWidth / scale + 'px';
    frame.style.height = `${height}px`;
    frame.style.transform = 'scale(' + scale + ')';
  }
  addEventListener('resize', fit);
  fit();
  frame.src = initialUrl;
  const api = document.createElement('script');
  api.src = 'https://w.soundcloud.com/player/api.js';
  api.onload = () => {
    function connect(url) {
      const own = frame,
        widget = SC.Widget(own);
      window.__pookiePause = () => widget.pause();
      widget.bind(SC.Widget.Events.READY, () => {
        if (own !== frame) return;
        if (url)
          requestAnimationFrame(() =>
            requestAnimationFrame(() => {
              if (own === frame) post('updated', url);
            }),
          );
        else post('ready');
      });
      widget.bind(SC.Widget.Events.ERROR, () => {
        if (own === frame) post('error');
      });
      widget.bind(SC.Widget.Events.PAUSE, () => {
        if (own === frame) post('paused');
      });
    }
    connect();
    // api.js load() serializes non-start_track options as booleans,
    // including color. Keep this host/API and refresh only the iframe
    // with the exact URL; a fresh proxy also has fresh READY state.
    window.__pookieReload = (url) => {
      const next = frame.cloneNode(false);
      next.removeAttribute('src');
      frame.replaceWith(next);
      frame = next;
      fit();
      frame.src = url;
      connect(url);
    };
  };
  api.onerror = () => post('error');
  document.head.append(api);
}
