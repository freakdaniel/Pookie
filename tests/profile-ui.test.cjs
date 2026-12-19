const test = require('node:test');
const assert = require('node:assert/strict');
const { summarize, motionSummary } = require('../scripts/profile-ui.cjs');

const trace = 'Direct2D / D3D11 GPU Example Card (10DE:1234)\nUI_READY_FRAME=1';
const frame = (FrameIndex, FrameMs) => ({ FrameIndex, FrameMs, LayoutMs: 1, RenderBodyMs: 2, PresentMs: .1 });
const sample = (...times) => summarize('example', { status: 0 }, trace,
    times.map((value, i) => frame(i + 1, value)));

test('the first interaction counts, the splash is reported separately', () => {
    const r = sample(82, 11, 9, 10);
    assert.equal(r.adapter, 'Example Card');
    assert.equal(r.startupMax, 82);
    assert.equal(r.frames, 3);
    assert.equal(r.p50, 10);
    assert.equal(r.max, 11);
    assert.equal(r.peakFrame, 2);
    assert.equal(r.deltaMax, 2);
    assert.equal(r.jumpsOver2, 0);
    assert.equal(r.budgetMet, true);
});

test('motion includes missed updates between changes and excludes the idle tail', () => {
    const r = motionSummary([0, 1, 1, 2, 3, 3].map((Offset, i) => ({ Offset, TimestampMs: i * 7 })));
    assert.equal(r.intervals, 3);
    assert.equal(r.over11, 1);
    assert.equal(r.max, 14);
    assert.equal(r.jumpsOver2, 2);
    assert.equal(r.budgetMet, false);
});

test('motion limits use raw ticks and distinguish spread from adjacent changes', () => {
    const motion = (...times) => motionSummary(times.map((TimestampMs, Offset) => ({ TimestampMs, Offset })));
    assert.equal(motion(0, 9, 20).budgetMet, true);
    assert.equal(motion(0, 9, 20.0001).over11, 1);
    assert.equal(motion(0, 9, 20.0001).jumpsOver2, 1);
    assert.equal(motion(0, 7, 16, 26).budgetMet, false);
    assert.throws(() => motion(0, 7, 7));
});

test('latency spikes and full range use raw values before rounding', () => {
    const r = sample(1, 10, 11.001, 8, 10.1);
    assert.equal(r.passed, true);
    assert.equal(r.over11, 1);
    assert.equal(r.jumpsOver2, 2);
    assert.equal(r.budgetMet, false);
    assert.equal(sample(1, 6, 8, 9).budgetMet, false);
});

test('gaps cannot hide missed frames or count as adjacent samples', () => {
    const r = summarize('gap', { status: 0 }, trace, [frame(2, 8), frame(3, 8), frame(6, 10)]);
    assert.equal(r.deltaMax, 0);
    assert.equal(r.budgetMet, false);
    assert.equal(sample(1).passed, false);
    assert.equal(summarize('early', { status: 0 }, '', [frame(1, 1)]).passed, false);
    assert.equal(summarize('failed', { status: 1 }, trace, [frame(2, 3)]).passed, false);
});
