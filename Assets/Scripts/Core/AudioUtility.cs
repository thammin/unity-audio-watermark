public static class AudioUtility
{
    public static float[] ToMono(float[] interleaved, int channels)
    {
        var mono = new float[interleaved.Length / channels];
        for (var i = 0; i < mono.Length; i++)
        {
            for (var c = 0; c < channels; c++)
                mono[i] += interleaved[i * channels + c];
            mono[i] /= channels;
        }
        return mono;
    }

    /// <summary>
    /// Adds the same watermark difference to every channel so a mono mixdown recovers it.
    /// </summary>
    public static float[] ApplyMonoDifference(float[] interleaved, int channels, float[] original, float[] watermarked)
    {
        var result = new float[interleaved.Length];
        for (var i = 0; i < interleaved.Length; i++)
            result[i] = interleaved[i] + watermarked[i / channels] - original[i / channels];
        return result;
    }

    /// <summary>
    /// Linear resampling, used to bring a codec's output back to the original sample rate.
    /// </summary>
    public static float[] Resample(float[] mono, int fromRate, int toRate)
    {
        if (fromRate == toRate) return mono;

        var result = new float[(int)((long)mono.Length * toRate / fromRate)];
        var step = (double)fromRate / toRate;
        for (var i = 0; i < result.Length; i++)
        {
            var position = i * step;
            var index = (int)position;
            var t = (float)(position - index);
            var a = mono[System.Math.Min(index, mono.Length - 1)];
            var b = mono[System.Math.Min(index + 1, mono.Length - 1)];
            result[i] = a + (b - a) * t;
        }
        return result;
    }

    public static double SignalToNoiseRatio(float[] original, float[] modified)
    {
        double signal = 0, noise = 0;
        for (var i = 0; i < original.Length; i++)
        {
            signal += original[i] * original[i];
            var diff = original[i] - modified[i];
            noise += diff * diff;
        }
        return 10 * System.Math.Log10(signal / noise);
    }
}
