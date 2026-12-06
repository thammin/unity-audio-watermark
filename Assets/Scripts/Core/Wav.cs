using System;
using System.IO;
using System.Text;

/// <summary>
/// Minimal RIFF WAVE reader/writer. Writes 16-bit PCM, reads 16-bit PCM and 32-bit float.
/// </summary>
public static class Wav
{
    public static void Write(string path, float[] interleaved, int channels, int sampleRate)
    {
        using var writer = new BinaryWriter(File.Create(path));
        var dataSize = interleaved.Length * 2;

        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);

        foreach (var sample in interleaved)
            writer.Write((short)Math.Round(Math.Clamp(sample, -1f, 1f) * short.MaxValue));
    }

    public static float[] Read(string path, out int channels, out int sampleRate)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.ReadBytes(12);

        channels = 0;
        sampleRate = 0;
        var format = 0;
        var bitsPerSample = 0;

        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadInt32();

            if (id == "fmt ")
            {
                format = reader.ReadInt16();
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadBytes(6);
                bitsPerSample = reader.ReadInt16();
                reader.ReadBytes(size - 16);
            }
            else if (id == "data")
            {
                // 0xFFFE is WAVE_FORMAT_EXTENSIBLE; afconvert uses it, the sample layout is the same
                var isFloat = format == 3 || (format == 0xFFFE && bitsPerSample == 32);
                var count = size / (bitsPerSample / 8);
                var samples = new float[count];
                for (var i = 0; i < count; i++)
                    samples[i] = isFloat ? reader.ReadSingle() : reader.ReadInt16() / 32768f;
                return samples;
            }
            else
            {
                reader.ReadBytes(size + (size & 1));
            }
        }

        throw new InvalidDataException($"No data chunk in {path}");
    }
}
