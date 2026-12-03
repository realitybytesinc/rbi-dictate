namespace RbiDictate.Core.Speech;

public static class AudioMath
{
    /// <summary>Converts 16-bit little-endian PCM to floats in [-1, 1], applying gain with clipping.</summary>
    public static float[] Pcm16ToFloat(ReadOnlySpan<byte> pcm, float gain = 1f)
    {
        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = (short)(pcm[2 * i] | (pcm[2 * i + 1] << 8)) / 32768f * gain;
            samples[i] = Math.Clamp(value, -1f, 1f);
        }
        return samples;
    }

    public static float Rms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0;
        }
        double sum = 0;
        foreach (var s in samples)
        {
            sum += s * s;
        }
        return (float)Math.Sqrt(sum / samples.Length);
    }

    /// <summary>
    /// True if no 50 ms window rises above the speech threshold — the recording is effectively silence.
    /// Used to discard Whisper's typical hallucinations on empty audio.
    /// </summary>
    public static bool IsMostlySilent(float[] samples, int sampleRate = 16000, float threshold = 0.01f)
    {
        var window = sampleRate / 20;
        for (var start = 0; start + window <= samples.Length; start += window)
        {
            if (Rms(samples.AsSpan(start, window)) > threshold)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Maps RMS to a 0..1 meter value on a rough dB scale (-60 dB → 0, 0 dB → 1).</summary>
    public static float MeterLevel(float rms)
    {
        if (rms <= 0)
        {
            return 0;
        }
        var db = 20 * Math.Log10(rms);
        return (float)Math.Clamp((db + 60) / 60, 0, 1);
    }
}
