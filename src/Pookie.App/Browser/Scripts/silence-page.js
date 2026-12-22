/** Keep native playback exclusive when the hidden website starts its own player. */
(() => {
  if (location.origin !== 'https://soundcloud.com' || window !== window.top || window.__pookieBrowserRequests)
    return;
  document.addEventListener(
    'play',
    (event) => {
      if (event.target instanceof HTMLMediaElement) event.target.pause();
    },
    true,
  );
  for (const media of document.querySelectorAll('audio,video')) media.pause();
})();
