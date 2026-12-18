using AcClient.Core.Dat;
using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using AcClient.Core.Tests.Textures;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Appearance;

/// <summary>ObjDesc wire parsing and the appearance resolver, on hand-built data.</summary>
public class ObjDescTests
{
    private static ObjDesc Sample() => new()
    {
        PaletteBase = 0x0400007E,
        SubPalettes = [new SubPalette(0x040002BD, 0, 0x18), new SubPalette(0x04001234, 0x18, 8), new SubPalette(0x0400ABCD, 0x20, 0)],
        TextureChanges = [new TextureChange(16, 0x05000123, 0x05009876), new TextureChange(16, 0x05000124, 0x05010000)],
        PartChanges = [new AnimPartChange(16, 0x01001234), new AnimPartChange(0, 0x01000001)],
    };

    [Fact]
    public void ObjDesc_round_trips_and_ends_aligned()
    {
        var w = new PacketWriter();
        Sample().Write(w);
        Assert.Equal(0, w.Length % 4);
        var bytes = w.ToArray();
        Assert.Equal(0x11, bytes[0]);
        Assert.Equal(3, bytes[1]);

        var r = new PacketReader(bytes);
        var desc = ObjDesc.Read(ref r);
        Assert.Equal(0, r.Remaining);
        Assert.Equal(0x0400007Eu, desc.PaletteBase);
        Assert.Equal(Sample().SubPalettes, desc.SubPalettes);
        Assert.Equal(Sample().TextureChanges, desc.TextureChanges);
        Assert.Equal(Sample().PartChanges, desc.PartChanges);
        Assert.Equal(0x18 * 8, desc.SubPalettes[1].FirstColor);
        Assert.Equal(2048, desc.SubPalettes[2].ColorCount); // length 0 = the whole palette
    }

    [Fact]
    public void Empty_ObjDesc_is_four_bytes()
    {
        var r = new PacketReader(new byte[] { 0x11, 0, 0, 0, 0xAA });
        var desc = ObjDesc.Read(ref r);
        Assert.True(desc.IsEmpty);
        Assert.Equal(0u, desc.PaletteBase);
        Assert.Equal(1, r.Remaining);
    }

    [Fact]
    public void ObjectCreate_keeps_reading_everything_after_the_model_data()
    {
        var w = new PacketWriter();
        w.Write(0x50000001u);
        Sample().Write(w);
        // Physics: Position (0x8000) | MTable (0x2) | CSetup (0x1).
        w.Write(0x8003u).Write(0x00000408u);
        w.Write(0xA9B40011u).Write(10f).Write(20f).Write(30f).Write(1f).Write(0f).Write(0f).Write(0f);
        w.Write(0x09000001u).Write(0x02000001u);
        for (int i = 0; i < 9; i++) w.Write((ushort)i);
        w.Align();
        // Weenie header: flags, name, packed wcid, packed icon, item type.
        w.Write(0u).WriteString16L("Tester").Write((ushort)1).Write((ushort)0x1234).Write((uint)ItemType.Creature);

        var obj = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        Assert.Equal("Tester", obj.Name);
        Assert.Equal(0x02000001u, obj.SetupId);
        Assert.Equal(0x09000001u, obj.MotionTableId);
        Assert.Equal(ItemType.Creature, obj.Type);
        Assert.Equal(3, obj.Appearance.SubPalettes.Count);
        Assert.Equal(0x01001234u, obj.Appearance.PartChanges[0].GfxObjId);
        Assert.Equal(10f, obj.Position!.Value.Local.X);
    }

    [Fact]
    public void ObjDescEvent_parses_guid_and_desc()
    {
        var w = new PacketWriter();
        w.Write(0x50000002u);
        Sample().Write(w);
        w.Write((ushort)5).Write((ushort)7);
        var (guid, desc) = WorldMessages.ReadObjDescEvent(new GameMessage((Opcode)0xF625, w.ToArray()));
        Assert.Equal(0x50000002u, guid);
        Assert.Equal(2, desc.TextureChanges.Count);
    }

    [Fact]
    public void Resolver_applies_part_and_texture_changes()
    {
        var parts = Enumerable.Range(0, 17).Select(i => 0x01000100u + (uint)i).ToArray();
        var resolved = ResolvedAppearance.Resolve(parts, Sample());
        Assert.Equal(0x01001234u, resolved.Parts[16]);
        Assert.Equal(0x01000001u, resolved.Parts[0]);
        Assert.Equal(0x01000101u, resolved.Parts[1]);
        Assert.Equal(0x05009876u, resolved.TextureOverride(16, 0x05000123));
        Assert.Equal(0u, resolved.TextureOverride(15, 0x05000123));
        Assert.Equal(3, resolved.Palette!.Ranges.Count);
        Assert.Equal(new PaletteRange(0x04001234, 192, 64), resolved.Palette.Ranges[1]);

        // A change for a part the setup doesn't have is ignored.
        var small = ResolvedAppearance.Resolve(new uint[] { 0x01000001 }, Sample());
        Assert.Single(small.Parts);
    }

    [Fact]
    public void Palette_swap_replaces_only_its_range_and_compares_by_content()
    {
        var swap = new PaletteSwap([new PaletteRange(0x04000002, 8, 8)]);
        var source = new Palette(0x04000002, Enumerable.Range(0, 32).Select(i => 0xFF000000u | (uint)i).ToArray());
        var colors = swap.Apply(new uint[32], id => id == 0x04000002 ? source : null);
        Assert.Equal(0u, colors[7]);
        Assert.Equal(0xFF000008u, colors[8]);
        Assert.Equal(0xFF00000Fu, colors[15]);
        Assert.Equal(0u, colors[16]);
        Assert.Equal(swap, new PaletteSwap([new PaletteRange(0x04000002, 8, 8)]));
        Assert.NotEqual(swap, new PaletteSwap([new PaletteRange(0x04000002, 8, 16)]));
    }
}

/// <summary>Animations, motion tables, the sequencer and palette swaps on the real retail dats (skipped if missing).</summary>
public class RealDatAnimationTests(RetailDatFixture dats, ITestOutputHelper output) : IClassFixture<RetailDatFixture>
{
    private static List<uint> Spread(DatDatabase dat, uint type, int count)
    {
        var ids = dat.Entries().Select(e => e.Id).Where(id => id >> 24 == type).OrderBy(id => id).ToList();
        int step = Math.Max(1, ids.Count / count);
        return ids.Where((_, i) => i % step == 0).ToList();
    }

    [Fact]
    public void Animations_parse_exactly()
    {
        if (dats.Portal is null) return;
        var ids = Spread(dats.Portal, 0x03, 1500);
        int ok = 0, trailing = 0;
        foreach (uint id in ids)
        {
            try
            {
                var anim = PartAnimation.Parse(dats.Portal.Read(id)!);
                Assert.Equal(id, anim.Id);
                if (anim.TrailingBytes != 0) { trailing++; output.WriteLine($"0x{id:X8}: {anim.TrailingBytes} trailing"); }
                foreach (var frame in anim.Frames)
                foreach (var part in frame)
                    Assert.InRange(part.Orientation.Length(), 0.9f, 1.1f);
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { output.WriteLine($"0x{id:X8}: {e.Message}"); }
        }
        output.WriteLine($"Animation: {ok}/{ids.Count} parsed, {trailing} with trailing bytes");
        Assert.True(ok >= ids.Count * 0.99, $"only {ok}/{ids.Count}");
        Assert.True(trailing <= ids.Count / 100);
    }

    [Fact]
    public void Motion_tables_parse_exactly()
    {
        if (dats.Portal is null) return;
        var ids = Spread(dats.Portal, 0x09, 100000);
        int ok = 0, trailing = 0;
        foreach (uint id in ids)
        {
            try
            {
                var table = MotionTable.Parse(dats.Portal.Read(id)!);
                Assert.Equal(id, table.Id);
                if (table.TrailingBytes != 0) { trailing++; output.WriteLine($"0x{id:X8}: {table.TrailingBytes} trailing"); }
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { output.WriteLine($"0x{id:X8}: {e.Message}"); }
        }
        output.WriteLine($"MotionTable: {ok}/{ids.Count} parsed, {trailing} with trailing bytes");
        Assert.True(ok >= ids.Count * 0.99, $"only {ok}/{ids.Count}");
        Assert.Equal(0, trailing);
    }

    [Fact]
    public void Setups_now_read_through_to_their_default_tables()
    {
        if (dats.Portal is null) return;
        var ids = Spread(dats.Portal, 0x02, 1500);
        int complete = 0, withTable = 0;
        foreach (uint id in ids)
        {
            var setup = Setup.Parse(dats.Portal.Read(id)!);
            if (!setup.PlacementsComplete) { output.WriteLine($"0x{id:X8} incomplete"); continue; }
            complete++;
            Assert.True(setup.DefaultMotionTable == 0 || setup.DefaultMotionTable >> 24 == 0x09, $"0x{id:X8}: table 0x{setup.DefaultMotionTable:X8}");
            Assert.True(setup.DefaultAnimation == 0 || setup.DefaultAnimation >> 24 == 0x03, $"0x{id:X8}: anim 0x{setup.DefaultAnimation:X8}");
            if (setup.DefaultMotionTable != 0) withTable++;
        }
        output.WriteLine($"Setup: {complete}/{ids.Count} complete, {withTable} with a motion table");
        Assert.True(complete >= ids.Count * 0.99);
    }

    [Fact]
    public void Human_motion_table_has_the_basic_cycles()
    {
        if (dats.Portal is null) return;
        var setup = Setup.Parse(dats.Portal.Read(0x02000001)!);
        output.WriteLine($"Human: table 0x{setup.DefaultMotionTable:X8}, height {setup.Height}, {setup.Parts.Count} parts");
        uint tableId = setup.DefaultMotionTable != 0 ? setup.DefaultMotionTable : 0x09000001; // humans get theirs from the server
        Assert.InRange(setup.Height, 1f, 3f);

        var lib = new AnimationLibrary(dats.Portal);
        var table = lib.GetMotionTable(tableId)!;
        Assert.NotNull(table);
        output.WriteLine($"default style 0x{table.DefaultStyle:X8}, {table.Cycles.Count} cycles, {table.Links.Count} link sets, {table.Modifiers.Count} modifiers");
        foreach (uint motion in new[] { AnimationSequencer.Ready, AnimationSequencer.WalkForward, AnimationSequencer.RunForward, AnimationSequencer.TurnRight, AnimationSequencer.SideStepRight })
        {
            var cycle = table.GetCycle(AnimationSequencer.NonCombat, motion);
            Assert.True(cycle is not null, $"no cycle for 0x{motion:X8}");
            foreach (var seg in cycle!.Anims)
            {
                var anim = lib.GetAnimation(seg.AnimId);
                Assert.NotNull(anim);
                output.WriteLine($"  0x{motion:X8}: anim 0x{seg.AnimId:X8} frames {seg.LowFrame}..{seg.HighFrame} of {anim!.FrameCount} @ {seg.Framerate} fps, {anim.PartCount} parts");
            }
        }
    }

    [Fact]
    public void Sequencer_moves_the_legs_when_running()
    {
        if (dats.Portal is null) return;
        var models = new ModelLibrary(dats.Portal);
        var setup = models.GetSetup(0x02000001)!;
        var lib = new AnimationLibrary(dats.Portal);
        var seq = new AnimationSequencer(lib.GetMotionTable(0x09000001), lib.GetAnimation, setup.DefaultFrames);

        seq.SetMotion(MotionState.Idle);
        Assert.True(seq.IsPlaying);
        seq.Advance(0.5);
        var standing = seq.Pose.ToArray();

        seq.SetMotion(MotionState.Idle with { ForwardCommand = AnimationSequencer.RunForward, ForwardSpeed = 1.5f });
        Assert.Equal(AnimationSequencer.RunForward, seq.Motion);
        float maxMove = 0;
        for (int step = 0; step < 30; step++)
        {
            seq.Advance(0.05);
            for (int p = 0; p < standing.Length; p++)
            {
                Assert.True(seq.Pose[p].Origin.Length() < 3f, $"part {p} flew to {seq.Pose[p].Origin}");
                maxMove = Math.Max(maxMove, (seq.Pose[p].Origin - standing[p].Origin).Length());
            }
        }
        output.WriteLine($"largest part movement running vs standing: {maxMove:F2} m");
        Assert.InRange(maxMove, 0.05f, 2f);

        // Turning left with no TurnLeft cycle plays TurnRight backwards.
        seq.SetMotion(MotionState.Idle with { TurnCommand = AnimationSequencer.TurnLeft });
        Assert.Contains(seq.Motion, new[] { AnimationSequencer.TurnLeft, AnimationSequencer.TurnRight });
        for (int i = 0; i < 40; i++) seq.Advance(0.05);
    }

    [Fact]
    public void Palette_swap_changes_a_human_texture()
    {
        if (dats.Portal is null || dats.Library is null) return;
        var lib = dats.Library;
        var models = new ModelLibrary(dats.Portal);

        // Find an indexed (palette) texture on the human body.
        uint surfaceId = 0;
        foreach (uint part in models.GetSetup(0x02000001)!.Parts)
        foreach (var sub in models.GetGfxObj(part)?.Submeshes ?? [])
        {
            var info = lib.GetSurfaceInfo(sub.SurfaceId);
            if (surfaceId == 0 && info is { IsSolid: false } && lib.IsIndexed(info.TextureId)) surfaceId = sub.SurfaceId;
        }
        Assert.NotEqual(0u, surfaceId);
        var plain = lib.GetSurface(surfaceId)!;

        // Swap the whole palette for another large one.
        uint other = dats.Portal.Entries().Select(e => e.Id)
            .Where(id => id >> 24 == 0x04).Skip(200)
            .First(id => lib.GetPalette(id) is { Colors.Length: >= 2048 });
        var swapped = lib.GetSurface(surfaceId, 0, new PaletteSwap([new PaletteRange(other, 0, 2048)]))!;
        int differing = Enumerable.Range(0, plain.Pixels.Length / 4).Count(i => plain.Pixels.AsSpan(i * 4, 3).SequenceCompareTo(swapped.Pixels.AsSpan(i * 4, 3)) != 0);
        output.WriteLine($"surface 0x{surfaceId:X8} with palette 0x{other:X8}: {differing}/{plain.Pixels.Length / 4} pixels changed");
        RetailDatFixture.SavePng($"swap_{surfaceId:X8}_plain", plain);
        RetailDatFixture.SavePng($"swap_{surfaceId:X8}_{other:X8}", swapped);
        Assert.True(differing > plain.Pixels.Length / 4 / 4);
    }
}
