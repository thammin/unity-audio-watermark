using System;

/// <summary>
/// Orthonormal 1D DCT-II / DCT-III, applied in place.
/// </summary>
public static class CosineTransform
{
    public static void DCT(float[] data)
    {
        var n = data.Length;
        var result = new float[n];
        var c = MathF.PI / (2f * n);
        var scale = MathF.Sqrt(2f / n);

        for (var k = 0; k < n; k++)
        {
            var sum = 0f;
            for (var i = 0; i < n; i++)
                sum += data[i] * MathF.Cos((2f * i + 1f) * k * c);
            result[k] = scale * sum;
        }

        result[0] /= MathF.Sqrt(2f);
        Array.Copy(result, data, n);
    }

    public static void IDCT(float[] data)
    {
        var n = data.Length;
        var result = new float[n];
        var c = MathF.PI / (2f * n);
        var scale = MathF.Sqrt(2f / n);

        for (var i = 0; i < n; i++)
        {
            var sum = data[0] / MathF.Sqrt(2f);
            for (var k = 1; k < n; k++)
                sum += data[k] * MathF.Cos((2f * i + 1f) * k * c);
            result[i] = scale * sum;
        }

        Array.Copy(result, data, n);
    }
}
