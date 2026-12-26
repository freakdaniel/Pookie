const browser = 'src/Pookie.App/Browser/Scripts/*.js';

const browserGlobals = [
    'AbortController', 'AudioContext', 'AudioWorkletNode', 'AudioWorkletProcessor', 'Blob', 'FormData',
    'HTMLMediaElement', 'Headers', 'MediaSource', 'Request', 'Response', 'TextDecoder', 'TextEncoder',
    'URL', 'XMLHttpRequest', 'addEventListener', 'atob', 'caches', 'cancelAnimationFrame', 'clearInterval',
    'clearTimeout', 'document', 'fetch', 'getComputedStyle', 'innerHeight', 'innerWidth', 'location',
    'navigator', 'registerProcessor', 'requestAnimationFrame', 'sampleRate', 'setInterval', 'setTimeout',
    'window', 'SC',
];
const injectedValues = [
    'ACCOUNT', 'API_ORIGIN', 'ARTIST_INSIGHTS', 'COMMENT_CREATE', 'COMMENT_DELETE', 'GRAPH_ORIGIN', 'MEDIA',
    'NORMALIZATION_MODULE', 'OPERATIONS', 'STUDIO', 'SITE_ORIGIN', 'TRACK_COMMENTS', 'TRACK_QUALITY',
    'TRACK_REPLIES', 'TRACK_SIDEBAR', 'VALIDATORS', 'DISPATCH_KEY',
].map(name => `__POOKIE_${name}__`);

module.exports = [
    { ignores: ['**/bin/**', '**/obj/**'] },
    {
        files: [browser, 'scripts/*.cjs', 'tools/**/*.cjs', 'tests/*.test.cjs'],
        rules: {
            'no-dupe-args': 'error',
            'no-dupe-keys': 'error',
            'no-duplicate-case': 'error',
            'no-fallthrough': 'error',
            'no-unreachable': 'error',
            'no-unsafe-optional-chaining': 'error',
            'no-async-promise-executor': 'error',
            'no-constant-binary-expression': 'error',
            'no-cond-assign': 'error',
        },
    },
    {
        files: [browser],
        languageOptions: {
            sourceType: 'script',
            globals: Object.fromEntries([...browserGlobals, ...injectedValues].map(name => [name, 'readonly'])),
        },
        rules: {
            'no-undef': 'error',
            'no-unused-vars': ['error', { caughtErrors: 'none', vars: 'local' }],
            'no-shadow': 'error',
            'max-depth': ['error', 5],
            'max-statements': ['error', 45, { ignoreTopLevelFunctions: true }],
            'no-unsafe-finally': 'error',
        },
    },
];
