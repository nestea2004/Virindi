using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.World.Map;

/// <summary>
/// Whether a spot lies within the walls of one of a landblock's buildings. Rooms are only ever
/// seen through doors, so some are laid out past the building they belong to (a town's green
/// tower has its portal's chamber beside it): drawn from outside, what is in them would stand in
/// the open.
/// </summary>
public static class BuildingWalls
{
    private const float Margin = 0.5f;

    /// <param name="at">Landblock-local, AC axes.</param>
    public static bool Hold(LandblockInfo info, ModelLibrary models, Vector3 at)
    {
        foreach (var b in info.Buildings)
        {
            var local = Vector3.Transform(at - b.Origin, Quaternion.Inverse(b.Orientation.LengthSquared() > 1e-8f ? Quaternion.Normalize(b.Orientation) : Quaternion.Identity));
            Vector3 min = new(float.MaxValue), max = new(float.MinValue);
            foreach (var (mesh, place) in models.GetSetupParts(b.ModelId))
            {
                if (mesh.Submeshes.Count == 0) continue;
                for (int c = 0; c < 8; c++)
                {
                    var corner = Vector3.Transform(new Vector3((c & 1) == 0 ? mesh.BoundsMin.X : mesh.BoundsMax.X, (c & 2) == 0 ? mesh.BoundsMin.Y : mesh.BoundsMax.Y, (c & 4) == 0 ? mesh.BoundsMin.Z : mesh.BoundsMax.Z), place);
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
            }
            if (local.X >= min.X - Margin && local.X <= max.X + Margin && local.Y >= min.Y - Margin && local.Y <= max.Y + Margin
                && local.Z >= min.Z - Margin && local.Z <= max.Z + Margin) return true;
        }
        return false;
    }
}
