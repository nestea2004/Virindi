using AcClient.Core.Dat.Models;

namespace AcClient.Core.Tests.Models;

/// <summary>GfxObjs whose degrade table never selects a model are not drawn (editor markers, invisible walls).</summary>
public class DegradeVisibilityTests(PortalDatFixture dat) : IClassFixture<PortalDatFixture>
{
    [Fact]
    public void Parse_ReadsLevels_AndEmptyFullDetailRangeMeansNeverDrawn()
    {
        // 0x11000118 as in the portal dat: the start-position arrow until 0 m, then nothing to FLT_MAX.
        byte[] data = Convert.FromHexString("1801001102000000CA280001010000000000000000000000000000000000000001000000FFFF7F7FFFFF7F7FFFFF7F7F");
        var info = GfxObjDegradeInfo.Parse(data);
        Assert.Equal(0x11000118u, info.Id);
        Assert.Equal(2, info.Levels.Count);
        Assert.Equal(0x010028CAu, info.Levels[0].GfxObjId);
        Assert.Equal(0f, info.Levels[0].MaxDist);
        Assert.Equal(0u, info.Levels[1].GfxObjId);
        Assert.True(info.NeverDrawn);
    }

    [Fact]
    public void Parse_NormalLodTable_IsDrawn()
    {
        // A model to 25 m, then nothing: drawn.
        var bytes = new List<byte>();
        void U(uint v) => bytes.AddRange(BitConverter.GetBytes(v));
        void F(float v) => bytes.AddRange(BitConverter.GetBytes(v));
        U(0x11000001); U(2);
        U(0x01000001); U(1); F(0); F(0); F(25);
        U(0); U(1); F(float.MaxValue); F(float.MaxValue); F(float.MaxValue);
        Assert.False(GfxObjDegradeInfo.Parse(bytes.ToArray()).NeverDrawn);
    }

    [Fact]
    public void StartPositionMarker_HasNoTriangles_ButFurnitureDoes()
    {
        if (dat.Portal is null) return; // dat not installed
        var lib = new ModelLibrary(dat.Portal);
        // Setup 0x02000C39: the new-character start arrow in the Holtburg Training Academy (EnvCell 0x860201AD).
        Assert.True(lib.IsNeverDrawn(0x010028CA));
        Assert.All(lib.GetSetupParts(0x02000C39), p => Assert.Equal(0, p.mesh.TriangleCount));
        // An ordinary model with a degrade table still draws.
        var normal = dat.GfxObjIds.Select(id => (id, mesh: lib.GetGfxObj(id))).First(x => x.mesh is { TriangleCount: > 0 });
        Assert.False(lib.IsNeverDrawn(normal.id));
    }
}
