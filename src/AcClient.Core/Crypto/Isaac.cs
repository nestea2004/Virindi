using System.Buffers.Binary;

namespace AcClient.Core.Crypto;

/// <summary>
/// AC's ISAAC variant, used to mask packet checksums. Seeded with a single 32-bit value
/// from ConnectRequest; values are handed out from the top of each 256-word block down.
/// </summary>
public sealed class Isaac
{
    private readonly uint[] _mm = new uint[256];
    private readonly uint[] _results = new uint[256];
    private uint _a, _b, _c;
    private int _offset = 255;

    public Isaac(uint seed) => Initialize(seed);

    public Isaac(ReadOnlySpan<byte> seed) : this(BinaryPrimitives.ReadUInt32LittleEndian(seed)) { }

    public uint Next()
    {
        uint value = _results[_offset];
        if (_offset > 0)
        {
            _offset--;
        }
        else
        {
            Scramble();
            _offset = 255;
        }
        return value;
    }

    private void Initialize(uint seed)
    {
        Span<uint> s = stackalloc uint[8];
        s.Fill(0x9E3779B9);
        for (int i = 0; i < 4; i++) Mix(s);

        // Two passes: the first folds in the (all-zero) result array, the second the memory.
        for (int pass = 0; pass < 2; pass++)
        {
            var source = pass == 0 ? _results : _mm;
            for (int j = 0; j < 256; j += 8)
            {
                for (int k = 0; k < 8; k++) s[k] += source[j + k];
                Mix(s);
                for (int k = 0; k < 8; k++) _mm[j + k] = s[k];
            }
        }

        _a = _b = _c = seed;
        Scramble();
    }

    private void Scramble()
    {
        _b += ++_c;
        for (int i = 0; i < 256; i++)
        {
            uint x = _mm[i];
            _a ^= (i & 3) switch
            {
                0 => _a << 13,
                1 => _a >> 6,
                2 => _a << 2,
                _ => _a >> 16,
            };
            _a += _mm[(i + 128) & 0xFF];
            uint y = _mm[(int)(x >> 2) & 0xFF] + _a + _b;
            _mm[i] = y;
            _b = _mm[(int)(y >> 10) & 0xFF] + x;
            _results[i] = _b;
        }
    }

    private static void Mix(Span<uint> x)
    {
        x[0] ^= x[1] << 11; x[3] += x[0]; x[1] += x[2];
        x[1] ^= x[2] >> 2;  x[4] += x[1]; x[2] += x[3];
        x[2] ^= x[3] << 8;  x[5] += x[2]; x[3] += x[4];
        x[3] ^= x[4] >> 16; x[6] += x[3]; x[4] += x[5];
        x[4] ^= x[5] << 10; x[7] += x[4]; x[5] += x[6];
        x[5] ^= x[6] >> 4;  x[0] += x[5]; x[6] += x[7];
        x[6] ^= x[7] << 8;  x[1] += x[6]; x[7] += x[0];
        x[7] ^= x[0] >> 9;  x[2] += x[7]; x[0] += x[1];
    }
}
