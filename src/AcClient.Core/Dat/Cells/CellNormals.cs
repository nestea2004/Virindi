using System.Numerics;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Dat.Cells;

/// <summary>
/// Which normals to light indoor cell geometry with. A cell structure shares each corner vertex
/// between the walls, floor and ceiling that meet there, and the vertex's stored normal is the
/// average of those faces (e.g. (0.58, 0.58, 0.58) in a room corner), or zero. Lit with those, a
/// flat wall's fan triangles shade unevenly along their diagonals and whole triangles turn away
/// from the light and go nearly black: they read as holes with a slanted edge, leaving what hangs
/// on the wall looking as if it floats. So a triangle keeps its vertex normals only when all of
/// them lie near its face (gently curved surfaces such as domes and arches stay smooth), and is
/// otherwise lit flat with its face normal.
/// </summary>
public static class CellNormals
{
    /// <summary>Smallest cosine (about 25°) between a vertex normal and its triangle's face for the vertex normal to be kept.</summary>
    public const float SmoothCos = 0.9f;

    /// <summary>
    /// For the triangle at <paramref name="first"/> (an index into <see cref="ModelSubmesh.Indices"/>):
    /// true with its face normal (AC axes, along cross(b - a, c - a)) when it should be lit flat;
    /// false when its stored vertex normals are fine to use.
    /// </summary>
    public static bool UseFaceNormal(ModelSubmesh sub, int first, out Vector3 face)
    {
        var a = sub.Positions[sub.Indices[first]];
        var cross = Vector3.Cross(sub.Positions[sub.Indices[first + 1]] - a, sub.Positions[sub.Indices[first + 2]] - a);
        face = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.UnitZ;
        for (int k = 0; k < 3; k++)
        {
            var n = sub.Normals[sub.Indices[first + k]];
            if (n.LengthSquared() < 1e-12f || Vector3.Dot(Vector3.Normalize(n), face) < SmoothCos) return true;
        }
        return false;
    }
}
