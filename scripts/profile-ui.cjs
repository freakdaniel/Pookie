#!/usr/bin/env node
// SPDX-FileCopyrightText: 2026 Daniel Freak
// SPDX-License-Identifier: BSD-3-Clause
// Run isolated UI fixtures one at a time. Never include a live account probe.
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

const cases = {
    home: {}, feed: {}, menus: {}, chrome: {}, settings: {}, mixes: {},
    'track-page': {}, 'user-profile': {}, expanded: {}, 'expanded-glass': {},
    'track-playback': {}, waveform: {}, 'track-description': {}, lyrics: {},
    'playlist-dialog': {}, collections: {}, scrolling: {}, 'likes-filter': {},
    'likes-edits': {}, 'queue-continuation': {}, 'search-links': {}, share: {},
    chats: {}, 'chat-emoji': {}, 'chat-navigation': {}, 'chat-drawer': {},
    'chat-media': {}, 'chat-music': {}, comments: {}, artwork: {}, buffer: {},
    language: {}, tooltips: {}, login: {}, memory: {}, 'playback-memory': {}, ui: {},
    library: { POOKIE_LIBRARY_SCROLL_PERF: '1' },
    detail: { POOKIE_SCROLL_PROBE: '1', POOKIE_SCROLL_CONTINUOUS_ONLY: '1' },
    'feed-scroll': { POOKIE_FEED_SCROLL_PERF: '1' },
    'menu-scroll': { POOKIE_GLASS_PERF: '1' },
    'search-queue': { POOKIE_SEARCH_QUEUE_ONLY: '1' },
    'filtered-queue': { POOKIE_FILTERED_QUEUE_ONLY: '1' },
    'global-playback': { POOKIE_GLOBAL_PLAYBACK_ONLY: '1' },
    'pooled-pages': { POOKIE_UI_POOL_ONLY: '1' },
    'playback-queue': { POOKIE_PLAYBACK_QUEUE_ONLY: '1' },
    'compact-actions': { POOKIE_COMPACT_INTERACTION_PROBE: '1' },
    overlays: { POOKIE_OVERLAY_FRAME_BUDGET: '1' },
    'track-quality': { POOKIE_TRACK_QUALITY_ONLY: '1' },
    'track-duration': { POOKIE_TRACK_DURATION_ONLY: '1' },
};

const hosts = {
    detail: 'track-page', 'feed-scroll': 'feed', 'menu-scroll': 'mixes',
    'compact-actions': 'collections', overlays: 'collections',
    'track-quality': 'track-page', 'track-duration': 'track-playback',
};

function summarize(name, result, trace, frames) {
    const ready = trace.match(/UI_READY_FRAME=(\d+)/);
    const display = trace.match(/PROBE_DISPLAY refresh=(\d+) dpi=(\d+)/);
    const boundary = Number(ready?.[1] || 0);
    const startup = frames.filter(f => f.FrameIndex <= boundary);
    frames = frames.filter(f => f.FrameIndex > boundary);
    const times = frames.map(f => f.FrameMs);
    const peak = frames.reduce((p, f) => !p || f.FrameMs > p.FrameMs ? f : p, null);
    const delta = [];
    for (let i = 1; i < frames.length; ++i)
        if (frames[i].FrameIndex === frames[i - 1].FrameIndex + 1)
            delta.push(Math.abs(times[i] - times[i - 1]));
    times.sort((a, b) => a - b);
    delta.sort((a, b) => a - b);
    const q = (a, f) => a.length ? +a[Math.ceil(a.length * f) - 1].toFixed(2) : null;
    const sorted = a => a.sort((x, y) => x - y);
    const row = { name, passed: result.status === 0 && frames.length > 0 && !!ready, frames: frames.length,
        error: result.error?.code || (result.status !== 0 ? trace.match(/^.*(?:FAILED|Exception:).*$/m)?.[0] || result.status : undefined),
        adapter: trace.match(/Direct2D \/ D3D11 GPU (.+?) \([\dA-F]{4}:/)?.[1] || trace.match(/OpenGL GPU (.+)/)?.[1],
        refresh: display && Number(display[1]), dpi: display && Number(display[2]),
        peakFrame: peak?.FrameIndex, peakAllocatedBytes: peak?.AllocatedBytes,
        startupFrames: startup.length, startupMax: q(sorted(startup.map(f => f.FrameMs)), 1),
        startupOver11: startup.filter(f => f.FrameMs > 11).length,
        p50: q(times, .5), p95: q(times, .95), p99: q(times, .99), max: q(times, 1),
        over11: times.filter(t => t > 11).length, delta95: q(delta, .95), deltaMax: q(delta, 1),
        jumpsOver2: delta.filter(t => t > 2).length,
        draw95: q(sorted(frames.map(f => f.RenderBodyMs)), .95), layout95: q(sorted(frames.map(f => f.LayoutMs)), .95),
        present95: q(sorted(frames.map(f => f.PresentMs)), .95) };
    const spread = times.at(-1) - times[0];
    row.spread = times.length ? +spread.toFixed(2) : null;
    row.budgetMet = row.passed && delta.length > 0 && delta.length === times.length - 1 &&
        !row.over11 && spread <= 2;
    return row;
}

// Measure intervals between changed positions at the end of native presentation.
// Retain repeated offsets inside a movement and exclude the trailing idle time.
// Compare the raw .NET TimeSpan ticks to avoid rounding a near miss into a pass.
function motionSummary(samples) {
    const gaps = [], jumps = [];
    let last = samples[0];
    for (const point of samples.slice(1)) {
        if (point.Offset === last.Offset) continue;
        const dt = Math.round(point.TimestampMs * 10000) - Math.round(last.TimestampMs * 10000);
        if (!Number.isSafeInteger(dt) || dt <= 0) throw new Error('Invalid motion timestamp');
        if (gaps.length) jumps.push(Math.abs(dt - gaps.at(-1)));
        gaps.push(dt);
        last = point;
    }
    if (gaps.length < 2) throw new Error('Insufficient presented motion samples');
    const ascending = (a, b) => a - b;
    gaps.sort(ascending);
    jumps.sort(ascending);
    const q = (ticks, fraction) => +(ticks[Math.ceil(ticks.length * fraction) - 1] / 10000).toFixed(2);
    const spread = gaps.at(-1) - gaps[0];
    return {
        intervals: gaps.length, p50: q(gaps, .5), p95: q(gaps, .95), max: q(gaps, 1),
        over11: gaps.filter(t => t > 110000).length, spread: +(spread / 10000).toFixed(2),
        delta95: q(jumps, .95), deltaMax: q(jumps, 1), jumpsOver2: jumps.filter(t => t > 20000).length,
        budgetMet: gaps.at(-1) <= 110000 && spread <= 20000
    };
}

function main() {
    const [exe, output, ...selected] = process.argv.slice(2);
    if (!exe || !output || !fs.existsSync(exe) || selected.some(key => !Object.hasOwn(cases, key)))
        throw new Error('Usage: node scripts/profile-ui.cjs <Release smoke host> <output folder> [case ...]');
    fs.mkdirSync(output, { recursive: true });
    const rows = [];
    // Keep GPU settings, but prevent inherited test modes from silently
    // replacing a fixture or enabling a live session.
    const base = Object.fromEntries(Object.entries(process.env).filter(([key]) =>
        !key.startsWith('POOKIE_') || ['POOKIE_GPU', 'POOKIE_DXGI_SYNC', 'POOKIE_EXPECTED_LANGUAGE',
            'POOKIE_LOG_CONSOLE_LEVEL', 'POOKIE_PROBE_POSITION'].includes(key)));
    for (const name of selected.length ? selected : Object.keys(cases)) {
        const test = hosts[name] ?? (Object.keys(cases[name]).length ? 'scrolling' : name);
        const flag = test === 'ui' ? '--ui-smoke-test' : '--' + test + '-ui-smoke-test';
        const file = path.resolve(output, name + '.json');
        const env = { ...base, ...cases[name], POOKIE_PERF_CAPTURE: file };
        const log = fs.openSync(path.resolve(output, name + '.log'), 'w');
        const started = Date.now();
        const args = [flag];
        if (name === 'language') args.push(env.POOKIE_EXPECTED_LANGUAGE || Intl.DateTimeFormat().resolvedOptions().locale);
        // The general fixture wraps the smoke host's silent audio backend.
        if (test !== 'ui') args.push('--no-audio');
        const result = spawnSync(path.resolve(exe), args, { env, stdio: ['ignore', log, log], timeout: 150000 });
        fs.closeSync(log);
        let frames = [];
        if (fs.existsSync(file) && fs.statSync(file).mtimeMs >= started - 1) {
            try { frames = JSON.parse(fs.readFileSync(file, 'utf8')); } catch { /* interrupted capture */ }
        }
        const trace = fs.readFileSync(path.resolve(output, name + '.log'), 'utf8');
        const row = summarize(name, result, trace, frames);
        for (const [, group] of trace.matchAll(/^WHEEL_MOTION ([\w-]+) /gm)) {
            const motion = path.resolve(output, name + '.' + group + '.motion.json');
            try {
                if (fs.statSync(motion).mtimeMs < started - 1) throw new Error('Stale motion capture');
                const summary = motionSummary(JSON.parse(fs.readFileSync(motion, 'utf8')));
                (row.motion ??= {})[group] = summary;
                row.budgetMet &&= summary.budgetMet;
            } catch (error) {
                row.error ??= group + ' ' + error.message;
                row.passed = row.budgetMet = false;
            }
        }
        console.log(JSON.stringify(row));
        rows.push(row);
        fs.writeFileSync(path.join(output, 'summary.json'), JSON.stringify(rows, null, 2));
        if (!row.passed) process.exitCode = 1;
        else if (!row.budgetMet && process.env.POOKIE_STRICT_TIMING === '1' && !process.exitCode) process.exitCode = 2;
    }
}

if (require.main === module) main();
module.exports = { summarize, motionSummary };
