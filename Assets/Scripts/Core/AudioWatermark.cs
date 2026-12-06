using System;
using System.Threading.Tasks;

/// <summary>
/// DWT + DCT spread-spectrum audio watermark. One bit per frame, the payload repeats until the clip ends.
/// A sync word in front of the payload lets extraction find the alignment again after the audio is cut.
/// </summary>
public static class AudioWatermark
{
    public const int DWTIteration = 2;
    public const int DCTBlockSize = 16;
    public const int SamplesPerBit = DCTBlockSize << DWTIteration;

    // With 44.1kHz input the approximation band is 0-5.5kHz, so each DCT bin is ~345Hz wide
    private static readonly int[] MidBands = { 3, 4, 5, 6 };

    private static readonly bool[] SyncWord = Payload.FromBytes(new byte[] { 0xB5, 0x2E, 0x91, 0x6C });

    // Extraction only needs the mid-band coefficients, so they're computed directly instead of a full DCT
    private static readonly float[,] MidBandBasis = CreateMidBandBasis();

    public static int Capacity(int sampleCount) => sampleCount / SamplesPerBit;

    public static int Repetitions(int sampleCount, int bitCount) => Capacity(sampleCount) / (SyncWord.Length + bitCount);

    public static float[] Embed(float[] samples, bool[] bits, float strength, int key)
    {
        var payload = new bool[SyncWord.Length + bits.Length];
        SyncWord.CopyTo(payload, 0);
        bits.CopyTo(payload, SyncWord.Length);

        var data = (float[])samples.Clone();
        var frameCount = Capacity(samples.Length);
        var transformLength = frameCount * SamplesPerBit;
        var subband = new float[transformLength];
        Array.Copy(data, subband, transformLength);

        Haar.Forward(subband, DWTIteration);

        var chips = CreateChips(payload.Length, key);
        var block = new float[DCTBlockSize];
        for (var frame = 0; frame < frameCount; frame++)
        {
            Array.Copy(subband, frame * DCTBlockSize, block, 0, DCTBlockSize);
            CosineTransform.DCT(block);

            var chip = GetChip(chips, frame);
            var sign = payload[frame % payload.Length] ? chip : -chip;
            var delta = sign * strength * GetMidBandRms(block);

            foreach (var band in MidBands)
                block[band] += delta;

            CosineTransform.IDCT(block);
            Array.Copy(block, 0, subband, frame * DCTBlockSize, DCTBlockSize);
        }

        Haar.Inverse(subband, DWTIteration);
        Array.Copy(subband, data, transformLength);
        return data;
    }

    /// <summary>
    /// Searches every sample offset and payload phase for the sync word, then decodes with the best alignment.
    /// </summary>
    public static bool[] Extract(float[] samples, int bitCount, int key)
    {
        var length = SyncWord.Length + bitCount;
        var period = length * 2;
        var chips = CreateChips(length, key);

        var bestScore = float.MinValue;
        float[] bestFold = null;
        var bestPhase = 0;
        var bestLock = new object();

        // Offsets are independent, so they're searched in parallel
        Parallel.For(0, SamplesPerBit, offset =>
        {
            var fold = FoldFrames(samples, offset, period);
            for (var phase = 0; phase < period; phase++)
            {
                var score = 0f;
                for (var i = 0; i < SyncWord.Length; i++)
                    score += GetBitScore(fold, chips, i, phase) * (SyncWord[i] ? 1 : -1);

                lock (bestLock)
                {
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestFold = fold;
                        bestPhase = phase;
                    }
                }
            }
        });

        var bits = new bool[bitCount];
        for (var i = 0; i < bitCount; i++)
            bits[i] = GetBitScore(bestFold, chips, SyncWord.Length + i, bestPhase) > 0;
        return bits;
    }

    public static float BitErrorRate(bool[] expected, bool[] actual)
    {
        var errors = 0;
        for (var i = 0; i < expected.Length; i++)
            if (expected[i] != actual[i]) errors++;
        return (float)errors / expected.Length;
    }

    /// <summary>
    /// Pseudo-random ±1 per payload bit, negated on every other repetition.
    /// Without the flip, a sustained tone would bias each bit the same way on every repetition.
    /// </summary>
    private static float GetChip(float[] chips, int frame)
    {
        var chip = chips[frame % chips.Length];
        return (frame / chips.Length) % 2 == 0 ? chip : -chip;
    }

    private static float[] CreateChips(int count, int key)
    {
        var random = new Random(key);
        var chips = new float[count];
        for (var i = 0; i < count; i++)
            chips[i] = random.Next(2) == 0 ? -1f : 1f;
        return chips;
    }

    /// <summary>
    /// Sums each frame's normalized mid-band value into its slot within one period (two repetitions).
    /// </summary>
    private static float[] FoldFrames(float[] samples, int offset, int period)
    {
        var frameCount = Capacity(samples.Length - offset);
        var subband = new float[frameCount * SamplesPerBit];
        Array.Copy(samples, offset, subband, 0, subband.Length);

        Haar.Forward(subband, DWTIteration);

        var fold = new float[period];
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sum = 0f;
            var squareSum = 0f;
            for (var b = 0; b < MidBands.Length; b++)
            {
                var coefficient = 0f;
                for (var i = 0; i < DCTBlockSize; i++)
                    coefficient += subband[frame * DCTBlockSize + i] * MidBandBasis[b, i];
                sum += coefficient;
                squareSum += coefficient * coefficient;
            }

            // Normalized so loud frames don't outvote quiet ones
            var rms = MathF.Sqrt(squareSum / MidBands.Length);
            if (rms > 0)
                fold[frame % period] += sum / rms;
        }
        return fold;
    }

    /// <summary>
    /// Fold slot k holds original frame k + phase. Each bit sits at two places per period, the second one sign-flipped.
    /// </summary>
    private static float GetBitScore(float[] fold, float[] chips, int bit, int phase)
    {
        var period = fold.Length;
        var first = fold[((bit - phase) % period + period) % period];
        var second = fold[((bit + chips.Length - phase) % period + period) % period];
        return chips[bit] * (first - second);
    }

    private static float[,] CreateMidBandBasis()
    {
        var basis = new float[MidBands.Length, DCTBlockSize];
        var scale = MathF.Sqrt(2f / DCTBlockSize);
        for (var b = 0; b < MidBands.Length; b++)
            for (var i = 0; i < DCTBlockSize; i++)
                basis[b, i] = scale * MathF.Cos((2f * i + 1f) * MidBands[b] * MathF.PI / (2f * DCTBlockSize));
        return basis;
    }

    private static float GetMidBandRms(float[] block)
    {
        var sum = 0f;
        foreach (var band in MidBands)
            sum += block[band] * block[band];
        return MathF.Sqrt(sum / MidBands.Length);
    }
}
