const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function script(name) {
  return fs.readFileSync(path.join(__dirname, '../src/Pookie.App/Browser/Scripts', name + '.js'), 'utf8');
}

test('login readiness waits for visible controls and posts once without animation frames', () => {
  const timers = [], messages = [];
  const control = {getBoundingClientRect: () => ({width: 10, height: 20})};
  let visible = false;
  vm.runInNewContext(script('login-ready'), {
    window: {__pookiePost: message => messages.push(message.data.kind)},
    document: {readyState: 'complete', getElementById: () => null, body: {querySelectorAll: () => [control]}},
    getComputedStyle: () => ({opacity: visible ? '1' : '0'}),
    setTimeout: fn => timers.push(fn), clearTimeout() {},
  });
  timers.shift()();
  assert.equal(messages.length, 0);
  visible = true;
  for (let i = 0; i < 3; i++) timers.shift()();
  assert.deepEqual(messages, ['ready']);
  assert.equal(timers.length, 0);
});

test('preview ignores callbacks from the replaced frame and identifies the new URL', () => {
  const messages = [], widgets = [];
  const frame = () => ({style: {}, cloneNode: frame, removeAttribute() {}, replaceWith() {}});
  let api;
  function Widget(element) {
    const handlers = {};
    widgets.push({element, handlers});
    return {bind: (name, fn) => { handlers[name] = fn; }, pause: () => handlers.pause()};
  }
  Widget.Events = {READY: 'ready', ERROR: 'error', PAUSE: 'pause'};
  const window = {chrome: {webview: {postMessage: value => messages.push(JSON.parse(value))}}};
  vm.runInNewContext('(' + script('widget-preview') + ')("one", 200, "fixture")', {
    window, SC: {Widget}, innerWidth: 300, innerHeight: 100, addEventListener() {},
    document: {getElementById: frame, createElement: () => ({}), head: {append: value => { api = value; }}},
    requestAnimationFrame: fn => fn(),
  });
  api.onload();
  assert.equal(widgets[0].element.style.height, '200px');
  widgets[0].handlers.ready();
  window.__pookieReload('two');
  widgets[0].handlers.error();
  widgets[0].handlers.ready();
  widgets[1].handlers.ready();
  window.__pookiePause();
  assert.deepEqual(messages, [
    {nonce: 'fixture', kind: 'ready'}, {nonce: 'fixture', kind: 'updated', url: 'two'},
    {nonce: 'fixture', kind: 'paused'},
  ]);
});
