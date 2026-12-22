'use strict';

// -1.5 dBFS leaves headroom for boosted sample peaks.
const peakCeiling = 0.8413951416451951;

/** Apply track correction before the separate user volume stage. */
class PookieGainProcessor extends AudioWorkletProcessor {
  constructor(options) {
    super();
    const db = options.processorOptions?.gainDb ?? 0;
    if (!Number.isFinite(db) || db < -24 || db > 6) throw new Error('Invalid track gain');
    this.gain = Math.pow(10, db / 20);
    this.limit = 1;
    this.release = 1 - Math.exp(-128 / (sampleRate * 0.5));
  }
  /**
   * @param {Float32Array[][]} inputs One input bus with planar channels.
   * @param {Float32Array[][]} outputs Missing or non-finite samples become silence.
   * @returns {boolean} Keep processing across gaps in the media stream.
   */
  process(inputs, outputs) {
    const input = inputs[0],
      output = outputs[0];
    if (!input?.length) return true;
    const gain = this.gain <= 1 ? this.gain : this.limitedGain(input);
    for (let ch = 0; ch < output.length; ch++) {
      for (let frame = 0; frame < input[0].length; frame++) {
        const sample = input[ch]?.[frame] ?? 0;
        output[ch][frame] = Number.isFinite(sample) ? sample * gain : 0;
      }
    }
    return true;
  }

  /** Link the limiter across channels to preserve the stereo image. */
  limitedGain(input) {
    let peak = 0;
    for (const channel of input) {
      for (const sample of channel) {
        if (Number.isFinite(sample)) peak = Math.max(peak, Math.abs(sample));
      }
    }
    const limit = peak === 0 ? 1 : Math.min(1, peakCeiling / (peak * this.gain));
    this.limit = limit < this.limit ? limit : this.limit + (limit - this.limit) * this.release;
    return this.gain * this.limit;
  }
}
registerProcessor('pookie-track-gain', PookieGainProcessor);
