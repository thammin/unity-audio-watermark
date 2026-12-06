/// <summary>
/// In-place multi-level 1D Haar wavelet transform.
/// After Forward, data[0 .. length >> levels] holds the approximation (low-frequency) band.
/// </summary>
public static class Haar
{
    public static void Forward(float[] data, int levels)
    {
        var temp = new float[data.Length];

        for (int level = 0, length = data.Length; level < levels; level++, length >>= 1)
        {
            var half = length >> 1;
            for (var i = 0; i < half; i++)
            {
                var a = data[2 * i];
                var b = data[2 * i + 1];
                temp[i] = (a + b) * 0.5f;
                temp[half + i] = (a - b) * 0.5f;
            }
            System.Array.Copy(temp, data, length);
        }
    }

    public static void Inverse(float[] data, int levels)
    {
        var temp = new float[data.Length];

        for (var level = levels - 1; level >= 0; level--)
        {
            var length = data.Length >> level;
            var half = length >> 1;
            for (var i = 0; i < half; i++)
            {
                var approx = data[i];
                var detail = data[half + i];
                temp[2 * i] = approx + detail;
                temp[2 * i + 1] = approx - detail;
            }
            System.Array.Copy(temp, data, length);
        }
    }
}
