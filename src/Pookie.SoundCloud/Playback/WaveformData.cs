using System.Text.Json;

namespace Pookie.SoundCloud;

/// <summary>Normalizes waveform envelopes and selects display bars</summary>
public static class WaveformData
{
    /// <summary>Samples one source value per bar to retain short peaks. Empty input produces no bars</summary>
    /// <param name="samples">Amplitudes in timeline order</param>
    /// <param name="count">Number of output bars, from 1 to 20,000</param>
    /// <exception cref="ArgumentOutOfRangeException">The bar count is outside the supported range</exception>
    /// <returns>Bar amplitudes, or an empty array for empty input</returns>
    public static float[] Resample(ReadOnlySpan<float> samples, int count) => Resample(samples, count, null);

    /// <summary>Samples one source value per bar to retain short peaks. Empty input produces no bars</summary>
    /// <param name="samples">Amplitudes in timeline order</param>
    /// <param name="count">Number of output bars, from 1 to 20,000</param>
    /// <param name="buffer">Reused only when its length matches and it does not overlap the input</param>
    /// <exception cref="ArgumentOutOfRangeException">The bar count is outside the supported range</exception>
    /// <returns>Bar amplitudes, or an empty array for empty input</returns>
    public static float[] Resample(ReadOnlySpan<float> samples, int count, float[]? buffer)
    {
        if (count is < 1 or > 20000) throw new ArgumentOutOfRangeException(nameof(count));
        if (samples.IsEmpty) return [];
        var bars = buffer?.Length == count && !samples.Overlaps(buffer) ? buffer : new float[count];
        for (var bar = 0; bar < count; bar++)
            bars[bar] = samples[(int)((long)bar * samples.Length / count)];
        return bars;
    }

    /// <summary>Converts the API envelope to normalized bar heights between zero and one</summary>
    /// <exception cref="JsonException">The waveform has invalid samples or dimensions</exception>
    /// <param name="root">Root JSON element of the response</param>
    /// <returns>Bar heights normalized to the range from zero to one</returns>
    public static float[] Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("samples", out var values) || values.ValueKind != JsonValueKind.Array ||
            values.GetArrayLength() is 0 or > 20000) throw new JsonException("Invalid waveform samples");
        var samples = new float[values.GetArrayLength()];
        float peak = 0;
        var index = 0;
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out var sample) || !float.IsFinite(sample) || sample < 0 || sample > 1000000)
                throw new JsonException("Invalid waveform amplitude");
            samples[index++] = sample;
            peak = Math.Max(peak, sample);
        }
        var scale = root.TryGetProperty("height", out var height) && height.ValueKind == JsonValueKind.Number && height.TryGetSingle(out var declared) &&
            float.IsFinite(declared) && declared > 0 ? Math.Max(peak, declared) : Math.Max(peak, 1);
        
        for (index = 0; index < samples.Length; index++)
        {
            var top = Math.Floor(Math.Pow(1 - samples[index] / scale, 2d / 3) * scale + .5);
            samples[index] = (float)Math.Clamp(1 - top / scale, 0, 1);
        }
        return samples;
    }
}
