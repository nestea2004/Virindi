using AcClient.Core.Dat.Sound;
using Godot;

namespace Virindi.Audio;

/// <summary>Turns dat Waves into Godot streams: PCM into <see cref="AudioStreamWav"/>, MP3 into <see cref="AudioStreamMP3"/>.</summary>
public static class WaveStreams
{
    /// <summary>A stream for the wave, or null for formats Godot cannot play (ADPCM, odd bit depths).</summary>
    public static AudioStream? Create(Wave wave, bool loop = false)
    {
        if (wave.IsMp3) return new AudioStreamMP3 { Data = wave.Data, Loop = loop };
        if (!wave.IsPcm || wave.BitsPerSample is not (8 or 16) || wave.Data.Length == 0) return null;

        byte[] data = wave.Data;
        if (wave.BitsPerSample == 8)
        {
            // WAV stores 8-bit samples unsigned; Godot expects them signed.
            data = (byte[])data.Clone();
            for (int i = 0; i < data.Length; i++) data[i] ^= 0x80;
        }
        else if (data.Length % 2 != 0)
        {
            data = data[..^1];
        }

        int frames = data.Length / Math.Max(1, wave.Channels * wave.BitsPerSample / 8);
        var stream = new AudioStreamWav
        {
            Format = wave.BitsPerSample == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = wave.SampleRate,
            Stereo = wave.Channels == 2,
            Data = data,
        };
        if (loop)
        {
            stream.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            stream.LoopBegin = 0;
            stream.LoopEnd = frames;
        }
        return stream;
    }
}
