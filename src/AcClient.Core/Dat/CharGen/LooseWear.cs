using AcClient.Core.Dat.Models;

namespace AcClient.Core.Dat.CharGen;

/// <summary>
/// The models that are armor or clothing lying loose. Rooms are furnished with such models (a helm on a
/// shop table), and the cell dat doesn't say what they are; the clothing tables do: one that dresses a
/// human body also names the model the piece has when nobody wears it.
/// </summary>
public static class LooseWear
{
    private const uint Man = 0x02000001, Woman = 0x0200004E;

    /// <summary>Setups of loose wear, and the bare GfxObj of each that has just one part. Unreadable tables are passed over.</summary>
    public static IReadOnlySet<uint> Models(DatDatabase portal, ModelLibrary library)
    {
        var found = new HashSet<uint>();
        foreach (uint id in portal.Entries().Where(e => e.Id >> 24 == 0x10).Select(e => e.Id).ToList())
        {
            ClothingTable? table;
            try { table = ClothingTable.Load(portal, id); }
            catch (Exception) { continue; }
            if (table is null || !table.BySetup.ContainsKey(Man) && !table.BySetup.ContainsKey(Woman)) continue;
            foreach (uint setup in table.BySetup.Keys)
                if (!IsBody(library, setup) && found.Add(setup) && library.GetSetup(setup) is { Parts: [var only] } && only != 0)
                    found.Add(only);
        }
        return found;
    }

    /// <summary>A body the table dresses (other races and creatures have theirs in it too): those have a skeleton of many parts.</summary>
    private static bool IsBody(ModelLibrary library, uint setup) =>
        setup is Man or Woman || library.GetSetup(setup) is not { Parts.Count: <= 8 };
}
