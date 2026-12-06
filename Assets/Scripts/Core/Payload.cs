using System.Text;

public static class Payload
{
    public static bool[] FromText(string text) => FromBytes(Encoding.UTF8.GetBytes(text));

    public static string ToText(bool[] bits) => Encoding.UTF8.GetString(ToBytes(bits));

    public static bool[] FromBytes(byte[] bytes)
    {
        var bits = new bool[bytes.Length * 8];
        for (var i = 0; i < bits.Length; i++)
            bits[i] = (bytes[i / 8] >> (7 - i % 8) & 1) == 1;
        return bits;
    }

    public static byte[] ToBytes(bool[] bits)
    {
        var bytes = new byte[bits.Length / 8];
        for (var i = 0; i < bytes.Length * 8; i++)
            if (bits[i]) bytes[i / 8] |= (byte)(1 << (7 - i % 8));
        return bytes;
    }
}
