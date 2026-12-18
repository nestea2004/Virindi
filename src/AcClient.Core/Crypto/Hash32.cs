using System.Buffers.Binary;

namespace AcClient.Core.Crypto;

/// <summary>
/// The 32-bit additive hash AC uses for packet checksums: the length in the high
/// word, plus every little-endian dword, plus any trailing bytes shifted big-end first.
/// </summary>
public static class Hash32
{
    public static uint Calculate(ReadOnlySpan<byte> data)
    {
        uint checksum = (uint)data.Length << 16;

        int whole = data.Length & ~3;
        for (int i = 0; i < whole; i += 4)
            checksum += BinaryPrimitives.ReadUInt32LittleEndian(data[i..]);

        int shift = 3;
        for (int i = whole; i < data.Length; i++)
            checksum += (uint)data[i] << (8 * shift--);

        return checksum;
    }
}
