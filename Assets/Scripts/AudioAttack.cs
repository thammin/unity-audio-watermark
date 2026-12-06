using System.Diagnostics;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum Attack
{
    UnityVorbis,
    UnityResample,
    AfconvertAAC,
}

/// <summary>
/// Round-trips audio through a real encoder and decoder.
/// </summary>
public static class AudioAttack
{
    // Must be inside Assets so AudioImporter can encode it
    private const string ImportPath = "Assets/AttackTemp/attack.wav";

    /// <summary>
    /// AudioImporter and AssetDatabase only work on the main thread. afconvert is an external process, so it can run anywhere.
    /// </summary>
    public static bool RequiresMainThread(Attack attack) => attack != Attack.AfconvertAAC;

    /// <param name="level">Vorbis: quality %, Resample: sample rate in Hz, AAC: bitrate in kbps.</param>
    public static float[] Apply(Attack attack, int level, float[] interleaved, int channels, int sampleRate, out int outputRate)
    {
        switch (attack)
        {
            case Attack.UnityVorbis:
                return ImportWithUnity(interleaved, channels, sampleRate, AudioCompressionFormat.Vorbis, level / 100f, sampleRate, out outputRate);
            case Attack.UnityResample:
                return ImportWithUnity(interleaved, channels, sampleRate, AudioCompressionFormat.PCM, 1, level, out outputRate);
            case Attack.AfconvertAAC:
                return EncodeWithAfconvert(interleaved, channels, sampleRate, level, out outputRate);
            default:
                throw new System.ArgumentOutOfRangeException(nameof(attack));
        }
    }

    private static float[] ImportWithUnity(float[] interleaved, int channels, int sampleRate,
        AudioCompressionFormat format, float quality, int targetRate, out int outputRate)
    {
#if UNITY_EDITOR
        Directory.CreateDirectory(Path.GetDirectoryName(ImportPath));
        Wav.Write(ImportPath, interleaved, channels, sampleRate);
        AssetDatabase.ImportAsset(ImportPath, ImportAssetOptions.ForceSynchronousImport);

        var importer = (AudioImporter)AssetImporter.GetAtPath(ImportPath);
        var settings = importer.defaultSampleSettings;
        settings.compressionFormat = format;
        settings.quality = quality;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.sampleRateSetting = targetRate == sampleRate ? AudioSampleRateSetting.PreserveSampleRate : AudioSampleRateSetting.OverrideSampleRate;
        settings.sampleRateOverride = (uint)targetRate;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();

        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ImportPath);
        clip.LoadAudioData();
        var result = new float[clip.samples * clip.channels];
        clip.GetData(result, 0);
        outputRate = clip.frequency;
        return result;
#else
        throw new System.NotSupportedException("AudioImporter attacks are only available in the Editor");
#endif
    }

    /// <summary>
    /// macOS only. afconvert ships with the OS, so there's nothing to install.
    /// Uses unique temp files and no Unity API so several encodes can run in parallel.
    /// </summary>
    private static float[] EncodeWithAfconvert(float[] interleaved, int channels, int sampleRate, int bitrate, out int outputRate)
    {
        var name = Path.Combine(Path.GetTempPath(), $"audio-watermark-{System.Guid.NewGuid():N}");
        var input = name + "_in.wav";
        var encoded = name + ".m4a";
        var decoded = name + "_out.wav";

        Wav.Write(input, interleaved, channels, sampleRate);
        Run("afconvert", $"-f m4af -d aac -b {bitrate * 1000} \"{input}\" \"{encoded}\"");
        Run("afconvert", $"-f WAVE -d LEI16 \"{encoded}\" \"{decoded}\"");

        var result = Wav.Read(decoded, out var decodedChannels, out outputRate);
        File.Delete(input);
        File.Delete(encoded);
        File.Delete(decoded);
        return decodedChannels == channels ? result : AudioUtility.ToMono(result, decodedChannels);
    }

    private static void Run(string fileName, string arguments)
    {
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(startInfo);
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new System.Exception($"{fileName} failed: {error}");
    }
}
