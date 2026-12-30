using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Models;

/// <summary>Shared handle on the real portal dat; null when it isn't installed.</summary>
public sealed class PortalDatFixture : IDisposable
{
    public static readonly string PortalPath = TestDats.File("client_portal.dat");

    public PortalDatFixture()
    {
        if (!File.Exists(PortalPath)) return;
        Portal = new DatDatabase(PortalPath);
        // Walk the directory once and take an evenly spread sample of each type.
        var gfx = new List<uint>();
        var setups = new List<uint>();
        foreach (var e in Portal.Entries())
        {
            if (e.Id >> 24 == 0x01) gfx.Add(e.Id);
            else if (e.Id >> 24 == 0x02) setups.Add(e.Id);
        }
        gfx.Sort();
        setups.Sort();
        GfxObjIds.AddRange(Spread(gfx, 800));
        SetupIds.AddRange(Spread(setups, 400));
        TotalGfxObjs = gfx.Count;
        TotalSetups = setups.Count;
    }

    private static IEnumerable<uint> Spread(List<uint> ids, int count)
    {
        int step = Math.Max(1, ids.Count / count);
        for (int i = 0; i < ids.Count; i += step) yield return ids[i];
    }

    public DatDatabase? Portal { get; }
    public List<uint> GfxObjIds { get; } = new();
    public List<uint> SetupIds { get; } = new();
    public int TotalGfxObjs { get; }
    public int TotalSetups { get; }

    public void Dispose() => Portal?.Dispose();
}

public class ModelReadingTests(PortalDatFixture dat, ITestOutputHelper output) : IClassFixture<PortalDatFixture>
{
    [Fact]
    public void Compressed_count_reads_one_two_and_four_byte_forms()
    {
        var r = new AcClient.Core.Net.PacketReader(new byte[] { 0x05, 0x81, 0x02, 0xC1, 0x02, 0x34, 0x12 });
        Assert.Equal(5u, r.ReadCompressedUInt32());
        Assert.Equal(0x102u, r.ReadCompressedUInt32());
        Assert.Equal(0x01021234u, r.ReadCompressedUInt32());
    }

    [Fact]
    public void Insides_are_drawn_once_and_only_when_asked_for()
    {
        ModelVertex At(float x, float y) => new(new Vector3(x, y, 0), Vector3.UnitZ, [Vector2.Zero]);
        var vertices = new Dictionary<ushort, ModelVertex> { [0] = At(0, 0), [1] = At(1, 0), [2] = At(0, 1), [3] = At(5, 0), [4] = At(6, 0), [5] = At(5, 1) };
        Polygon Of(SidesType sides, params short[] ids) => new() { Sides = sides, VertexIds = ids, PosUVIndices = new byte[ids.Length], NegUVIndices = new byte[ids.Length] };
        int Triangles(bool insides, params Polygon[] polygons) => ModelMesh.Build(1, [0x08000001], vertices, polygons, insides).TriangleCount;

        var single = Of(SidesType.Single, 0, 1, 2);
        Assert.Equal(1, Triangles(false, single));
        Assert.Equal(2, Triangles(true, single));
        Assert.Equal(2, Triangles(true, Of(SidesType.Both, 0, 1, 2)));
        // A sheet that already has a polygon for each side gets no more; the loose one beside it does.
        Assert.Equal(4, Triangles(true, single, Of(SidesType.Single, 2, 1, 0), Of(SidesType.Single, 3, 4, 5)));
    }

    [Fact]
    public void An_open_helm_gets_an_inside()
    {
        if (dat.Portal is null) return;
        var library = new ModelLibrary(dat.Portal);
        var plain = library.GetGfxObj(0x01000C06)!;
        var filled = library.GetFilledGfxObj(0x01000C06)!;
        Assert.Equal(plain.TriangleCount * 2, filled.TriangleCount);
        Assert.Equal(plain.Submeshes.Select(s => s.SurfaceId), filled.Submeshes.Select(s => s.SurfaceId));
        Assert.Same(plain, library.GetGfxObj(0x01000C06));
    }

    [Fact]
    public void A_helm_furnishing_a_shop_is_known_for_loose_wear()
    {
        if (dat.Portal is null) return;
        var library = new ModelLibrary(dat.Portal);
        var wear = AcClient.Core.Dat.CharGen.LooseWear.Models(dat.Portal, library);
        // The mail helm on the Holtburg shop table (cell 0xA9B4012A), as a Setup and as its one part.
        Assert.Contains(0x02000268u, wear);
        Assert.Contains(0x01000C06u, wear);
        int Triangles(bool insides) => library.GetSetupParts(0x02000268, insides).Sum(p => p.mesh.TriangleCount);
        Assert.Equal(Triangles(false) * 2, Triangles(true));
        // Not people, nor the shop's table, stool, bottle, sword, cupboard and stairs.
        foreach (uint other in new uint[] { 0x02000001, 0x0200004E, 0x0200011F, 0x02000121, 0x020002FA, 0x02000125, 0x02000266, 0x020001B4 })
            Assert.DoesNotContain(other, wear);
        // Nothing the size of a person (the biggest, a scarecrow costume, is 1.53 m): no creature's body slipped in.
        foreach (uint id in wear)
        {
            var points = library.GetSetupParts(id).SelectMany(p => p.mesh.Submeshes.SelectMany(s => s.Positions.Select(v => Vector3.Transform(v, p.transform)))).ToList();
            if (points.Count == 0) continue;
            float tall = points.Max(p => p.Z) - points.Min(p => p.Z);
            if (tall > 1.2f) output.WriteLine($"0x{id:X8}: {tall:0.00} m tall, {library.GetSetup(id)?.Parts.Count} parts");
            Assert.True(tall < 1.6f, $"0x{id:X8} is {tall:0.00} m tall");
        }
        output.WriteLine($"{wear.Count} models of loose wear");
    }

    [Fact]
    public void Garbage_does_not_throw_from_the_library()
    {
        var lib = new ModelLibrary(id => id == 0x01000001 ? new byte[] { 1, 2, 3 } : null);
        Assert.Null(lib.GetGfxObj(0x01000001));
        Assert.NotNull(lib.FailureReason(0x01000001));
        Assert.Null(lib.GetGfxObj(0x01000002));
        Assert.Empty(lib.GetSetupParts(0x02000002));
    }

    [Fact]
    public void Real_gfxobjs_parse_with_sane_geometry()
    {
        if (dat.Portal is null) return; // dat not installed
        int ok = 0, polys = 0, failed = 0, aligned = 0, opposed = 0, trailing = 0;
        var sides = new Dictionary<SidesType, int>();
        var stipple = new Dictionary<StipplingType, int>();
        foreach (uint id in dat.GfxObjIds)
        {
            GfxObj gfx;
            try { gfx = GfxObj.Parse(dat.Portal.Read(id)!); }
            catch (Exception e) { failed++; output.WriteLine($"0x{id:X8}: {e.Message}"); continue; }

            Assert.Equal(id, gfx.Id);
            if (gfx.TrailingBytes != 0) { trailing++; output.WriteLine($"0x{id:X8}: {gfx.TrailingBytes} trailing bytes"); }
            Assert.NotEmpty(gfx.Vertices);
            foreach (var p in gfx.Polygons.Values)
            {
                polys++;
                sides[p.Sides] = sides.GetValueOrDefault(p.Sides) + 1;
                stipple[p.Stippling] = stipple.GetValueOrDefault(p.Stippling) + 1;
                Assert.InRange(p.VertexIds.Length, 3, 64);
                Assert.All(p.VertexIds, v => Assert.True(gfx.Vertices.ContainsKey((ushort)v)));
                Assert.InRange(p.PosSurface, (short)0, (short)(gfx.Surfaces.Count - 1));

                // Winding check: geometric normal of the stored order versus the vertex normals.
                var a = gfx.Vertices[(ushort)p.VertexIds[0]];
                var b = gfx.Vertices[(ushort)p.VertexIds[1]];
                var c = gfx.Vertices[(ushort)p.VertexIds[2]];
                float d = Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal + b.Normal + c.Normal);
                if (d > 1e-9f) aligned++; else if (d < -1e-9f) opposed++;
            }

            var mesh = ModelMesh.Build(gfx);
            foreach (var s in mesh.Submeshes)
            {
                Assert.Equal(0, s.Indices.Count % 3);
                Assert.Equal(s.Positions.Count, s.Normals.Count);
                Assert.Equal(s.Positions.Count, s.UVs.Count);
                Assert.All(s.Indices, i => Assert.InRange(i, 0, s.Positions.Count - 1));
            }
            int expected = gfx.Polygons.Values.Sum(p => (p.VertexIds.Length - 2) * (((p.Stippling & StipplingType.NoPos) == 0 ? 1 : 0) + (p.HasNegativeSide ? 1 : 0)));
            Assert.Equal(expected, mesh.TriangleCount);
            ok++;
        }
        output.WriteLine($"GfxObj: {ok}/{dat.GfxObjIds.Count} sampled of {dat.TotalGfxObjs} parsed, {failed} failed, {trailing} with trailing bytes, {polys} polygons");
        output.WriteLine($"winding vs vertex normals: {aligned} counter-clockwise, {opposed} clockwise");
        output.WriteLine("sides: " + string.Join(", ", sides.Select(kv => $"{kv.Key}={kv.Value}")));
        output.WriteLine("stippling: " + string.Join(", ", stipple.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.True(dat.GfxObjIds.Count > 100);
        Assert.True(trailing <= ok / 50, $"{trailing} files had unread bytes");
        Assert.True(ok >= dat.GfxObjIds.Count * 0.98, $"only {ok}/{dat.GfxObjIds.Count} parsed");
        Assert.True(aligned > opposed * 10, "stored polygon order should be counter-clockwise about the normals");
    }

    [Fact]
    public void Real_setups_parse_with_sane_parts()
    {
        if (dat.Portal is null) return;
        int ok = 0, incomplete = 0, withParents = 0, withScale = 0;
        foreach (uint id in dat.SetupIds)
        {
            Setup setup;
            try { setup = Setup.Parse(dat.Portal.Read(id)!); }
            catch (Exception e) { output.WriteLine($"0x{id:X8}: {e.Message}"); continue; }

            Assert.Equal(id, setup.Id);
            Assert.All(setup.Parts, p => Assert.True(p == 0 || p >> 24 == 0x01, $"part 0x{p:X8}")); // a few setups have empty (0) parts
            Assert.True(setup.ParentIndex.Count is 0 || setup.ParentIndex.Count == setup.Parts.Count);
            Assert.True(setup.DefaultFrames.Count == 0 || setup.DefaultFrames.Count == setup.Parts.Count);
            foreach (var f in setup.DefaultFrames)
            {
                Assert.InRange(f.Orientation.Length(), 0.9f, 1.1f);
                Assert.True(f.Origin.Length() < 1000f);
            }
            if (!setup.PlacementsComplete) incomplete++;
            if (setup.ParentIndex.Count > 0) withParents++;
            if (setup.DefaultScale.Count > 0) withScale++;
            ok++;
        }
        output.WriteLine($"Setup: {ok}/{dat.SetupIds.Count} sampled of {dat.TotalSetups} parsed; {incomplete} stopped at hooks; {withParents} with parents; {withScale} with scales");
        Assert.True(ok >= dat.SetupIds.Count * 0.98, $"only {ok}/{dat.SetupIds.Count} parsed");
    }

    [Fact]
    public void Library_composes_real_setups()
    {
        if (dat.Portal is null) return;
        var lib = new ModelLibrary(dat.Portal);

        var human = lib.GetSetupParts(0x02000001);
        Assert.True(human.Count > 5, $"0x02000001 composed {human.Count} parts: {lib.FailureReason(0x02000001)}");
        Assert.Same(human, lib.GetSetupParts(0x02000001));
        foreach (var (mesh, t) in human)
        {
            // The placeholder part 0x010001EC is never drawn (its degrade table selects no model).
            Assert.True(mesh.TriangleCount > 0 || lib.IsNeverDrawn(mesh.GfxObjId));
            output.WriteLine($"part 0x{mesh.GfxObjId:X8} at {t.Translation} tris {mesh.TriangleCount}");
        }

        // Parts are spread out in object space (z up), not all at the origin.
        float height = human.Max(p => p.transform.Translation.Z) - human.Min(p => p.transform.Translation.Z);
        Assert.True(height > 0.5f, $"part spread {height}");

        uint gfxId = dat.GfxObjIds[0];
        var single = lib.GetSetupParts(gfxId);
        Assert.Single(single);
        Assert.Equal(Matrix4x4.Identity, single[0].transform);
        Assert.Same(lib.GetGfxObj(gfxId), single[0].mesh);

        int composed = dat.SetupIds.Take(200).Count(id => lib.GetSetupParts(id).Count > 0);
        output.WriteLine($"composed {composed}/200 setups; failures: {lib.Failures.Count}");
        foreach (var f in lib.Failures.Take(10)) output.WriteLine($"  0x{f.Key:X8}: {f.Value}");
        Assert.True(composed >= 180);
    }
}
