using System.IO;
using System.Media;

namespace SubGuardManager;

/// <summary>
/// 软件自带独立提示音（PCM WAV 内存合成），不依赖 Windows 系统通知音效，
/// 即使系统提示音被静音也能正常按软件开关播放轻柔双音提示。
/// </summary>
public static class SoundHelper
{
    private static readonly Lazy<byte[]> ChimeWavBytes = new(BuildGentleChimeWav);

    public static void PlayGentleChime()
    {
        try
        {
            Task.Run(() =>
            {
                try
                {
                    using var ms = new MemoryStream(ChimeWavBytes.Value, writable: false);
                    using var player = new SoundPlayer(ms);
                    player.PlaySync();
                }
                catch { }
            });
        }
        catch { }
    }

    private static byte[] BuildGentleChimeWav()
    {
        const int sampleRate = 44100;
        const double durationSec = 0.55;
        var totalSamples = (int)(sampleRate * durationSec);
        var pcm = new short[totalSamples];

        // 柔和双音（C6 -> G6 轻风铃感，振幅适中不刺耳）
        const double f1 = 1046.50; // C6
        const double f2 = 1567.98; // G6

        for (var i = 0; i < totalSamples; i++)
        {
            var t = (double)i / sampleRate;
            double sample = 0;

            if (t < 0.28)
            {
                var env = Math.Sin(Math.Min(1.0, t / 0.015) * Math.PI / 2.0) * Math.Exp(-t * 9.0);
                sample += Math.Sin(2.0 * Math.PI * f1 * t) * env * 0.24;
            }
            if (t >= 0.14)
            {
                var t2 = t - 0.14;
                var env2 = Math.Sin(Math.Min(1.0, t2 / 0.015) * Math.PI / 2.0) * Math.Exp(-t2 * 7.5);
                sample += Math.Sin(2.0 * Math.PI * f2 * t2) * env2 * 0.22;
            }

            pcm[i] = (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        var dataSize = pcm.Length * 2;
        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataSize);
        foreach (var s in pcm)
            bw.Write(s);
        bw.Flush();
        return ms.ToArray();
    }
}
