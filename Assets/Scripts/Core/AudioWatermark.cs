using System;
using System.Threading.Tasks;

/// <summary>
/// DWT + DCT audio watermark using spread-transform dither modulation (STDM). One bit per frame, the payload repeats until the clip ends.
/// A sync word in front of the payload lets extraction find the alignment again after the audio is cut.
/// The decoder needs the same key and strength as the encoder.
/// </summary>
public static class AudioWatermark
{
    public const int DWTIteration = 2;
    public const int DCTBlockSize = 16;
    public const int SamplesPerBit = DCTBlockSize << DWTIteration;

    // With 44.1kHz input the approximation band is 0-5.5kHz, so each DCT bin is ~345Hz wide
    private static readonly int[] MidBands = { 3, 4, 5, 6 };

    // Untouched neighbours of the mid band. Their loudness sets the quantization step, so the decoder can recompute it
    private static readonly int[] ReferenceBands = { 1, 2, 7, 8, 9, 10 };

    // Frames quieter than this are left alone, there's nothing to hide the watermark in
    private const float MinReference = 1e-4f;

    private static readonly bool[] SyncWord = Payload.FromBytes(new byte[] { 0xB5, 0x2E, 0x91, 0x6C });

    // Extraction runs once per sample offset, so it uses a precomputed DCT basis instead of CosineTransform
    private static readonly float[,] DCTBasis = CreateDCTBasis();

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

        var direction = CreateDirection(key);
        var block = new float[DCTBlockSize];
        for (var frame = 0; frame < frameCount; frame++)
        {
            Array.Copy(subband, frame * DCTBlockSize, block, 0, DCTBlockSize);
            CosineTransform.DCT(block);

            var reference = GetReference(block);
            if (reference < MinReference) continue;

            var step = strength * reference;
            var projection = Project(block, direction);
            var target = Quantize(projection, step, payload[frame % payload.Length] ? step / 2 : 0);

            for (var i = 0; i < MidBands.Length; i++)
                block[MidBands[i]] += (target - projection) * direction[i];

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
    public static bool[] Extract(float[] samples, int bitCount, float strength, int key)
    {
        var length = SyncWord.Length + bitCount;
        var direction = CreateDirection(key);

        var bestScore = float.MinValue;
        float[] bestFold = null;
        var bestPhase = 0;
        var bestLock = new object();

        // Offsets are independent, so they're searched in parallel
        Parallel.For(0, SamplesPerBit, offset =>
        {
            var fold = FoldFrames(samples, offset, length, strength, direction);
            for (var phase = 0; phase < length; phase++)
            {
                var score = 0f;
                for (var i = 0; i < SyncWord.Length; i++)
                    score += fold[Wrap(i - phase, length)] * (SyncWord[i] ? 1 : -1);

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
            bits[i] = bestFold[Wrap(SyncWord.Length + i - bestPhase, length)] > 0;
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
    /// Pseudo-random ±1/2 per mid band (a unit vector). Only this direction of the mid band is quantized.
    /// </summary>
    private static float[] CreateDirection(int key)
    {
        var random = new Random(key);
        var direction = new float[MidBands.Length];
        for (var i = 0; i < direction.Length; i++)
            direction[i] = random.Next(2) == 0 ? -0.5f : 0.5f;
        return direction;
    }

    /// <summary>
    /// Bit 0 snaps to multiples of step, bit 1 to the grid shifted by half a step.
    /// </summary>
    private static float Quantize(float value, float step, float offset)
    {
        return MathF.Round((value - offset) / step) * step + offset;
    }

    /// <summary>
    /// +1 when exactly on the bit-1 grid, -1 when exactly on the bit-0 grid.
    /// </summary>
    private static float GetSoftBit(float projection, float step)
    {
        var distance0 = MathF.Abs(projection - Quantize(projection, step, 0));
        var distance1 = MathF.Abs(projection - Quantize(projection, step, step / 2));
        return (distance0 - distance1) / (step / 2);
    }

    /// <summary>
    /// Sums each frame's soft bit into its slot within one payload length.
    /// </summary>
    private static float[] FoldFrames(float[] samples, int offset, int length, float strength, float[] direction)
    {
        var frameCount = Capacity(samples.Length - offset);
        var subband = new float[frameCount * SamplesPerBit];
        Array.Copy(samples, offset, subband, 0, subband.Length);

        Haar.Forward(subband, DWTIteration);

        var fold = new float[length];
        var block = new float[DCTBlockSize];
        for (var frame = 0; frame < frameCount; frame++)
        {
            for (var k = 0; k < DCTBlockSize; k++)
            {
                var coefficient = 0f;
                for (var i = 0; i < DCTBlockSize; i++)
                    coefficient += subband[frame * DCTBlockSize + i] * DCTBasis[k, i];
                block[k] = coefficient;
            }

            var reference = GetReference(block);
            if (reference < MinReference) continue;

            fold[frame % length] += GetSoftBit(Project(block, direction), strength * reference);
        }
        return fold;
    }

    private static float Project(float[] block, float[] direction)
    {
        var projection = 0f;
        for (var i = 0; i < MidBands.Length; i++)
            projection += block[MidBands[i]] * direction[i];
        return projection;
    }

    private static float GetReference(float[] block)
    {
        var sum = 0f;
        foreach (var band in ReferenceBands)
            sum += block[band] * block[band];
        return MathF.Sqrt(sum / ReferenceBands.Length);
    }

    private static int Wrap(int index, int length) => (index % length + length) % length;

    /// <summary>
    /// Same orthonormal DCT-II as CosineTransform.DCT, as a matrix.
    /// </summary>
    private static float[,] CreateDCTBasis()
    {
        var basis = new float[DCTBlockSize, DCTBlockSize];
        for (var k = 0; k < DCTBlockSize; k++)
        {
            var scale = MathF.Sqrt((k == 0 ? 1f : 2f) / DCTBlockSize);
            for (var i = 0; i < DCTBlockSize; i++)
                basis[k, i] = scale * MathF.Cos((2f * i + 1f) * k * MathF.PI / (2f * DCTBlockSize));
        }
        return basis;
    }
}
