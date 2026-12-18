using System.Buffers.Binary;

namespace AcClient.Core.Dat.Sound;

/// <summary>How a wave's sample data is encoded (the WAVEFORMATEX format tag).</summary>
public enum WaveFormat : ushort
{
    Pcm = 0x0001,
    AdPcm = 0x0002,
    Mp3 = 0x0055,
}

/// <summary>
/// A Wave (portal file 0x0Axxxxxx): a Windows WAVEFORMATEX header followed by the sample data.
/// Most are 8/16-bit PCM; some are MPEG layer-3 (format 0x55), whose data is a raw MP3 stream.
/// </summary>
public sealed class Wave
{
    public uint Id { get; private init; }
    /// <summary>The raw format header (WAVEFORMATEX, 18 bytes, or longer for MP3).</summary>
    public byte[] Header { get; private init; } = [];
    /// <summary>The sample data: little-endian PCM frames, or MP3 frames.</summary>
    public byte[] Data { get; private init; } = [];

    public WaveFormat Format => (WaveFormat)BinaryPrimitives.ReadUInt16LittleEndian(Header);
    public int Channels => BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(2));
    public int SampleRate => (int)BinaryPrimitives.ReadUInt32LittleEndian(Header.AsSpan(4));
    public int AverageBytesPerSecond => (int)BinaryPrimitives.ReadUInt32LittleEndian(Header.AsSpan(8));
    public int BlockAlign => BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(12));
    public int BitsPerSample => BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(14));

    public bool IsPcm => Format == WaveFormat.Pcm;
    public bool IsMp3 => Format == WaveFormat.Mp3;

    /// <summary>Length in seconds, from the average byte rate (exact for PCM, close for MP3).</summary>
    public double Duration => AverageBytesPerSecond > 0 ? (double)Data.Length / AverageBytesPerSecond : 0;

    /// <summary>Parses a Wave file. Throws <see cref="InvalidDataException"/> on bad data.</summary>
    public static Wave Parse(byte[] data)
    {
        if (data.Length < 12) throw new InvalidDataException("Wave file shorter than its header.");
        uint id = BinaryPrimitives.ReadUInt32LittleEndian(data);
        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        int dataSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        if (headerSize < 16 || headerSize > 256 || dataSize < 0 || 12L + headerSize + dataSize > data.Length)
            throw new InvalidDataException($"Wave 0x{id:X8}: header {headerSize} + data {dataSize} bytes do not fit in {data.Length}.");

        var wave = new Wave
        {
            Id = id,
            Header = data.AsSpan(12, headerSize).ToArray(),
            Data = data.AsSpan(12 + headerSize, dataSize).ToArray(),
        };
        if (wave.Channels is < 1 or > 2 || wave.SampleRate is < 1000 or > 192000)
            throw new InvalidDataException($"Wave 0x{id:X8}: {wave.Channels} channels at {wave.SampleRate} Hz.");
        return wave;
    }

    /// <summary>The wave as a standalone .wav file (RIFF with this header), for PCM and ADPCM waves.</summary>
    public byte[] ToWavFile()
    {
        int fmtSize = Format == WaveFormat.Pcm ? 16 : Header.Length;
        var file = new byte[12 + 8 + fmtSize + 8 + Data.Length];
        var s = file.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], file.Length - 8);
        "WAVE"u8.CopyTo(s[8..]);
        "fmt "u8.CopyTo(s[12..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], fmtSize);
        Header.AsSpan(0, fmtSize).CopyTo(s[20..]);
        int at = 20 + fmtSize;
        "data"u8.CopyTo(s[at..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[(at + 4)..], Data.Length);
        Data.CopyTo(s[(at + 8)..]);
        return file;
    }
}
