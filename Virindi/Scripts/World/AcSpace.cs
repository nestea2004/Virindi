using Godot;
using AcPosition = AcClient.Core.World.Position;

namespace Virindi.World;

/// <summary>
/// Converts AC's world coordinates (x east, y north, z up, the whole map ~49 km across) into
/// Godot's (y up, -z north), relative to a movable origin so floats stay precise near the player.
/// </summary>
public static class AcSpace
{
    /// <summary>The AC global position that sits at Godot's origin.</summary>
    public static System.Numerics.Vector3 Origin { get; set; }

    public static Vector3 ToGodot(System.Numerics.Vector3 acGlobal)
    {
        var d = acGlobal - Origin;
        return new Vector3(d.X, d.Z, -d.Y);
    }

    public static Vector3 ToGodot(AcPosition position) => ToGodot(position.Global);

    /// <summary>AC's map coordinates, e.g. "42.1N, 33.6E", for a global position.</summary>
    public static string MapCoordinates(System.Numerics.Vector3 acGlobal)
    {
        float ns = acGlobal.Y / 240f - 101.95f;
        float ew = acGlobal.X / 240f - 101.95f;
        return $"{Math.Abs(ns):0.0}{(ns >= 0 ? "N" : "S")}, {Math.Abs(ew):0.0}{(ew >= 0 ? "E" : "W")}";
    }
}
