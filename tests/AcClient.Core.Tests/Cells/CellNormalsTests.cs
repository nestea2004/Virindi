using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Tests.Cells;

public class CellNormalsTests(CellDatFixture dat) : IClassFixture<CellDatFixture>
{
    private static ModelSubmesh Triangle(params Vector3[] normals)
    {
        var sub = new ModelSubmesh();
        sub.Positions.AddRange([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)]); // face +z
        sub.Normals.AddRange(normals);
        sub.UVs.AddRange([default, default, default]);
        sub.Indices.AddRange([0, 1, 2]);
        return sub;
    }

    [Fact]
    public void Vertex_normals_near_the_face_are_kept()
    {
        var tilted = Vector3.Normalize(new Vector3(0.2f, 0, 1));
        Assert.False(CellNormals.UseFaceNormal(Triangle(Vector3.UnitZ, tilted, Vector3.UnitZ), 0, out var face));
        Assert.Equal(Vector3.UnitZ, face);
    }

    [Fact]
    public void Corner_averaged_or_zero_normals_give_the_face_normal()
    {
        var corner = Vector3.Normalize(new Vector3(1, 1, 1));
        Assert.True(CellNormals.UseFaceNormal(Triangle(Vector3.UnitZ, corner, Vector3.UnitZ), 0, out var face));
        Assert.Equal(Vector3.UnitZ, face);
        Assert.True(CellNormals.UseFaceNormal(Triangle(Vector3.UnitZ, Vector3.Zero, Vector3.UnitZ), 0, out _));
    }

    [Fact]
    public void Training_academy_start_room_walls_are_lit_flat()
    {
        // 0x860201AD, the new-character room: its corner vertices carry averaged normals (the wall
        // behind the trophies has (0.95, -0.32, 0) and (-0.58, -0.58, 0.58) on a (0, -1, 0) face),
        // which left half of the wall quad unlit. That wall must light flat, along its face.
        if (dat.Library is not { } lib) return;
        var cell = lib.GetCells(0x86, 0x02).Single(c => c.Cell.Id == 0x860201AD);
        Assert.NotNull(cell.Mesh);
        int wall = 0;
        foreach (var sub in cell.Mesh!.Submeshes)
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                bool useFace = CellNormals.UseFaceNormal(sub, i, out var face);
                if (Vector3.Dot(face, -Vector3.UnitY) < 0.99f) continue;
                Assert.True(useFace, $"triangle {i / 3} of the trophy wall kept its vertex normals");
                wall++;
            }
        Assert.Equal(2, wall);
    }
}
