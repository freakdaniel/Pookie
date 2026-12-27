using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Estimates a track-wide volume correction from a waveform envelope</summary>
public static class WaveformNormalization
{
    /// <summary>Estimates a fixed correction between -24 and +6 dB from gated waveform energy. Silence yields zero</summary>
    /// <exception cref="JsonException">The waveform has invalid samples or dimensions</exception>
    /// <param name="root">Root JSON element of the response</param>
    /// <returns>Gain adjustment in decibels, or zero for silence</returns>
    public static double EstimateGainDb(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("height", out var height) || height.ValueKind != JsonValueKind.Number ||
            !height.TryGetDouble(out var scale) || !double.IsFinite(scale) || scale is <= 0 or > 1000000 ||
            !root.TryGetProperty("samples", out var values) || values.ValueKind != JsonValueKind.Array ||
            values.GetArrayLength() is 0 or > 20000) throw new JsonException("Invalid waveform envelope.");
        var powers = new double[values.GetArrayLength()];
        double energy = 0;
        var index = 0;
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var sample) || !double.IsFinite(sample) || sample < 0 || sample > scale)
                throw new JsonException("Invalid waveform amplitude.");
            var amplitude = sample / scale;
            powers[index++] = amplitude * amplitude;
            energy += amplitude * amplitude;
        }
        
        var gate = Math.Max(.0001, energy / powers.Length * .1);
        energy = 0; var count = 0;
        foreach (var power in powers) if (power >= gate) { energy += power; count++; }
        if (count == 0) return 0;
        const double referenceEnvelope = .25;
        return Math.Clamp(20 * Math.Log10(referenceEnvelope / Math.Sqrt(energy / count)), -24, 6);
    }
}
