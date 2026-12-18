using AcClient.Core.Crypto;

namespace AcClient.Core.Tests;

public class CryptoTests
{
    [Fact]
    public void Hash32_adds_length_words_and_tail_bytes_high_first()
    {
        // length 6 => 6 << 16; one dword 0x04030201; tail bytes 0x05 << 24 and 0x06 << 16
        byte[] data = { 1, 2, 3, 4, 5, 6 };
        uint expected = (6u << 16) + 0x04030201u + (5u << 24) + (6u << 16);
        Assert.Equal(expected, Hash32.Calculate(data));
    }

    [Fact]
    public void Hash32_of_empty_is_zero() => Assert.Equal(0u, Hash32.Calculate(ReadOnlySpan<byte>.Empty));

    [Theory]
    [InlineData(0u)]
    [InlineData(0x12345678u)]
    [InlineData(0xDEADBEEFu)]
    public void Isaac_matches_reference_transcription_across_block_boundaries(uint seed)
    {
        var ours = new Isaac(seed);
        var reference = new ReferenceIsaac(BitConverter.GetBytes(seed));
        for (int i = 0; i < 1000; i++)
            Assert.Equal(reference.Next(), ours.Next());
    }

    [Fact]
    public void Isaac_streams_differ_by_seed()
    {
        var a = new Isaac(1);
        var b = new Isaac(2);
        Assert.NotEqual(a.Next(), b.Next());
    }

    /// <summary>
    /// A line-for-line transcription of ACE's ISAAC (ACE.Common/Cryptography/ISAAC.cs), kept
    /// deliberately unidiomatic as an oracle for the cleaned-up implementation.
    /// </summary>
    private sealed class ReferenceIsaac
    {
        private uint offset = 255u, a, b, c;
        private readonly uint[] mm = new uint[256], randRsl = new uint[256];

        public ReferenceIsaac(byte[] keyBytes)
        {
            uint[] abcdefgh = new uint[8];
            for (int i = 0; i < 8; i++) abcdefgh[i] = 0x9E3779B9;
            for (int i = 0; i < 4; i++) Shuffle(abcdefgh);
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 256; j += 8)
                {
                    for (int k = 0; k < 8; k++) abcdefgh[k] += (i < 1) ? randRsl[j + k] : mm[j + k];
                    Shuffle(abcdefgh);
                    for (int k = 0; k < 8; k++) mm[j + k] = abcdefgh[k];
                }
            a = BitConverter.ToUInt32(keyBytes, 0);
            c = b = a;
            Scramble();
        }

        public uint Next()
        {
            var v = randRsl[offset];
            if (offset > 0) offset--; else { Scramble(); offset = 255u; }
            return v;
        }

        private void Scramble()
        {
            b += ++c;
            for (int i = 0; i < 256; i++)
            {
                var x = mm[i];
                switch (i & 3)
                {
                    case 0: a ^= (a << 0x0D); break;
                    case 1: a ^= (a >> 0x06); break;
                    case 2: a ^= (a << 0x02); break;
                    case 3: a ^= (a >> 0x10); break;
                }
                a += mm[(i + 128) & 0xFF];
                uint y;
                mm[i] = y = mm[(int)(x >> 2) & 0xFF] + a + b;
                randRsl[i] = b = mm[(int)(y >> 10) & 0xFF] + x;
            }
        }

        private static void Shuffle(uint[] x)
        {
            x[0] ^= x[1] << 0x0B; x[3] += x[0]; x[1] += x[2];
            x[1] ^= x[2] >> 0x02; x[4] += x[1]; x[2] += x[3];
            x[2] ^= x[3] << 0x08; x[5] += x[2]; x[3] += x[4];
            x[3] ^= x[4] >> 0x10; x[6] += x[3]; x[4] += x[5];
            x[4] ^= x[5] << 0x0A; x[7] += x[4]; x[5] += x[6];
            x[5] ^= x[6] >> 0x04; x[0] += x[5]; x[6] += x[7];
            x[6] ^= x[7] << 0x08; x[1] += x[6]; x[7] += x[0];
            x[7] ^= x[0] >> 0x09; x[2] += x[7]; x[0] += x[1];
        }
    }
}
