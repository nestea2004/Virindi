using System.Buffers.Binary;
using AcClient.Core.Dat.Sound;

namespace AcClient.Core.Tests.Sound;

/// <summary>Sound parsing and hook tracking on synthetic data (no dats needed).</summary>
public class SoundUnitTests
{
    private static byte[] WaveFile(ushort format, ushort channels, int rate, ushort bits, byte[] samples)
    {
        var header = new byte[18];
        int align = channels * bits / 8;
        BinaryPrimitives.WriteUInt16LittleEndian(header, format);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), rate);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), rate * align);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), (ushort)align);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), bits);
        var file = new byte[12 + header.Length + samples.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(file, 0x0A000123);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), header.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), samples.Length);
        header.CopyTo(file, 12);
        samples.CopyTo(file, 30);
        return file;
    }

    [Fact]
    public void Wave_reads_header_and_data()
    {
        var w = Wave.Parse(WaveFile(1, 1, 22050, 16, new byte[22050 * 2]));
        Assert.Equal(0x0A000123u, w.Id);
        Assert.True(w.IsPcm);
        Assert.Equal(22050, w.SampleRate);
        Assert.Equal(16, w.BitsPerSample);
        Assert.Equal(1.0, w.Duration, 3);
        var wav = w.ToWavFile();
        Assert.Equal(44 + 22050 * 2, wav.Length);
    }

    [Fact]
    public void Wave_rejects_truncated_data() =>
        Assert.Throws<InvalidDataException>(() => Wave.Parse(WaveFile(1, 1, 22050, 16, new byte[10])[..30]));

    [Fact]
    public void Sound_table_parses_and_picks_by_cumulative_probability()
    {
        var b = new List<byte>();
        void U(uint v) => b.AddRange(BitConverter.GetBytes(v));
        void F(float v) => b.AddRange(BitConverter.GetBytes(v));
        U(0x20000001); U(0);
        U(0);                                   // empty leading list
        b.AddRange(BitConverter.GetBytes((ushort)1)); b.AddRange(BitConverter.GetBytes((ushort)8));
        U((uint)SoundType.Footstep1);
        U(2);
        U(0x0A000001); F(0); F(0.25f); F(0.5f);
        U(0x0A000002); F(0); F(0.5f); F(1f);
        U(0);
        var t = SoundTable.Parse(b.ToArray());

        Assert.Equal(0x0A000001u, t.Pick(SoundType.Footstep1, 0.1)?.WaveId);
        Assert.Equal(0x0A000002u, t.Pick(SoundType.Footstep1, 0.6)?.WaveId);
        Assert.Null(t.Pick(SoundType.Footstep1, 0.9)); // past every entry: silence
        Assert.Null(t.Pick(SoundType.Open, 0.1));
    }

    [Fact]
    public void Tracker_fires_hooks_crossed_including_wraps_and_direction()
    {
        SoundHook[] hooks =
        [
            new(2, HookDirection.Both, SoundHookKind.Table, (uint)SoundType.Footstep1),
            new(6, HookDirection.Forward, SoundHookKind.Table, (uint)SoundType.Footstep2),
            new(4, HookDirection.Backward, SoundHookKind.Wave, 0x0A000001),
        ];
        var tracker = new SoundHookTracker(_ => hooks);

        // An animation of frames 0 to 7, looping.
        AnimationPlace At(int segment, double frame, bool forward = true, int motion = 1, uint anim = 0x03000001, bool held = false) =>
            new(motion, segment, anim, frame, forward, held ? (int)frame : forward ? 0 : 7, held ? (int)frame : forward ? 7 : 0, held);

        Assert.Empty(tracker.Update(At(1, 0.5)));
        Assert.Single(tracker.Update(At(1, 2.1)));                                // frame 2
        Assert.Empty(tracker.Update(At(1, 2.9)));                                 // same frame
        Assert.Empty(tracker.Update(At(1, 5.0)));                                 // 3..5: not the backward hook on 4
        Assert.Equal([6, 2], tracker.Update(At(2, 3.0)).Select(h => h.Frame));    // round the loop: 6, 7, then 0..3
        Assert.Equal([4, 2], tracker.Update(At(3, 1.5, forward: false, motion: 2)).Select(h => h.Frame).OrderDescending()); // backwards from the end
        Assert.Empty(tracker.Update(At(4, 0.5, motion: 3)));                      // cut short: what was left stays silent
        Assert.Single(tracker.Update(At(5, 2.0, motion: 4, anim: 0x03000002)));   // a new animation, from its start
    }

    [Fact]
    public void A_held_frame_is_silent_but_the_swing_from_it_is_not()
    {
        IReadOnlyList<SoundHook> hooks = [new(0, HookDirection.Forward, SoundHookKind.Table, (uint)SoundType.Open)];
        var tracker = new SoundHookTracker(_ => hooks);
        AnimationPlace Shut(int motion, int segment) => new(motion, segment, 0x03000001, 0, true, 0, 0, Held: true);
        Assert.Empty(tracker.Update(Shut(1, 1)));                                                  // closed when it comes into view
        Assert.Single(tracker.Update(new(2, 2, 0x03000001, 0.4, true, 0, 30, Held: false)));       // opens from the same frame
        Assert.Empty(tracker.Update(new(3, 3, 0x03000001, 3, false, 30, 0, Held: false)));
        Assert.Empty(tracker.Update(Shut(3, 4)));                                                  // comes to rest
    }
}
