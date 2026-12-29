using System.Numerics;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.World.Appearance;

/// <summary>
/// Some leggings are cut to sit under a breastplate: worn over a bare chest they end a few
/// centimetres below it, and one looks straight through the character. This finds those, so the
/// character's own waist can be drawn in the opening.
/// </summary>
public static class WaistGap
{
    private const int Waist = 0, Chest = 9, HumanParts = 17;

    /// <summary>The character's own waist part (a GfxObj) if what is worn leaves an opening that it closes; else 0.</summary>
    public static uint Filler(Setup setup, IReadOnlyList<uint> worn, IReadOnlyList<PartFrame> pose, Func<uint, ModelMesh?> mesh)
    {
        if (setup.Parts.Count < HumanParts || worn.Count < HumanParts || pose.Count <= Chest || worn[Waist] == setup.Parts[Waist]) return 0;
        // A waist or chest hidden on purpose (under a robe) isn't an opening.
        if (mesh(worn[Waist]) is not { TriangleCount: > 0 } legs || mesh(worn[Chest]) is not { TriangleCount: > 0 } chest
            || mesh(setup.Parts[Waist]) is not { TriangleCount: > 0 } own) return 0;
        float chestBottom = Height(chest, Chest, top: false);
        return Height(legs, Waist, top: true) < chestBottom && Height(own, Waist, top: true) > chestBottom ? setup.Parts[Waist] : 0;

        float Height(ModelMesh m, int part, bool top)
        {
            var place = pose[part].ToMatrix(part < setup.DefaultScale.Count ? setup.DefaultScale[part] : Vector3.One);
            var heights = m.Submeshes.SelectMany(s => s.Positions).Select(p => Vector3.Transform(p, place).Z);
            return top ? heights.Max() : heights.Min();
        }
    }
}
