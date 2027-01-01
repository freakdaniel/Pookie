namespace Pookie.Audio;

internal readonly record struct AdtsSegment(int SampleRate, int ShortFrameCount)
{
    internal static AdtsSegment Inspect(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<int> rates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];
        var rate = 0;
        for (var frames = 1; frames <= 3; frames++)
        {
            if (data.Length < 7 || data[0] != 0xff || (data[1] & 0xf6) != 0xf0) return default;
            var index = (data[2] >> 2) & 15;
            if (index >= rates.Length || (rate != 0 && rate != rates[index])) return default;
            rate = rates[index];
            var length = ((data[3] & 3) << 11) | (data[4] << 3) | (data[5] >> 5);
            var header = (data[1] & 1) == 0 ? 9 : 7;
            if (length <= header || length > data.Length) return default;
            // Only AAC-LC with a single raw data block has the sample count used below.
            if (data[2] >> 6 != 1 || (data[6] & 3) != 0) return new(rate, 0);
            data = data[length..];
            if (data.IsEmpty && frames < 3) return new(rate, frames);
        }
        return new(rate, 0);
    }

    internal int SampleLimit(int outputRate, int channels) =>
        ShortFrameCount == 0 ? int.MaxValue : ShortFrameCount * 1024 * channels * (outputRate == 2 * SampleRate ? 2 : 1);
}
