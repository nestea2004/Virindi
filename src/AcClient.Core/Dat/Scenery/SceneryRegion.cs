using AcClient.Core.Net;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// The scenery tables of the Region (portal.dat 0x13000000): the SceneDesc's scene types (each a
/// list of Scene files, 0x12xxxxxx) and, per terrain type, the 32 scene-type slots a terrain
/// vertex's 5-bit scenery index selects from.
/// </summary>
public sealed class SceneryRegion
{
    private SceneryRegion(uint[][] sceneTypes, uint[][] terrainSceneTypes)
    {
        SceneTypes = sceneTypes;
        TerrainSceneTypes = terrainSceneTypes;
    }

    /// <summary>Scene ids (0x12) of each scene type, indexed by scene type number.</summary>
    public IReadOnlyList<uint[]> SceneTypes { get; }

    /// <summary>Scene type numbers per terrain type, indexed [terrain type][scenery index].</summary>
    public IReadOnlyList<uint[]> TerrainSceneTypes { get; }

    /// <summary>
    /// The scenes a vertex with this terrain type and scenery index may use; empty when the
    /// tables have no entry for it.
    /// </summary>
    public IReadOnlyList<uint> ScenesFor(int terrainType, int sceneryIndex)
    {
        if (terrainType >= TerrainSceneTypes.Count) return [];
        var slots = TerrainSceneTypes[terrainType];
        if (sceneryIndex >= slots.Length) return [];
        uint sceneType = slots[sceneryIndex];
        return sceneType < SceneTypes.Count ? SceneTypes[(int)sceneType] : [];
    }

    /// <summary>Parses the region bytes, stepping over LandDefs, GameTime, SkyDesc and SoundDesc.</summary>
    public static SceneryRegion Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        r.ReadUInt32(); // region number
        r.ReadUInt32(); // version
        SkipPString(ref r);
        r.Skip(8 * 4 + 256 * 4); // LandDefs: 8 dwords, then the height table

        SkipGameTime(ref r);

        uint parts = r.ReadUInt32();
        if ((parts & 0x10) != 0) SkipSky(ref r);
        if ((parts & 0x01) != 0) SkipSound(ref r);

        var sceneTypes = Array.Empty<uint[]>();
        if ((parts & 0x02) != 0)
        {
            sceneTypes = new uint[Count(ref r)][];
            for (int i = 0; i < sceneTypes.Length; i++)
            {
                r.ReadUInt32(); // sound table index
                sceneTypes[i] = ReadUInts(ref r);
            }
        }

        var terrain = new uint[Count(ref r)][];
        for (int i = 0; i < terrain.Length; i++)
        {
            SkipPString(ref r); // name
            r.ReadUInt32();     // map colour
            terrain[i] = ReadUInts(ref r);
        }

        return new SceneryRegion(sceneTypes, terrain);
    }

    private static uint[] ReadUInts(ref PacketReader r)
    {
        var values = new uint[Count(ref r)];
        for (int i = 0; i < values.Length; i++) values[i] = r.ReadUInt32();
        return values;
    }

    private static void SkipGameTime(ref PacketReader r)
    {
        r.ReadDouble();     // zero time of year
        r.Skip(3 * 4);      // zero year, day length, days per year
        SkipPString(ref r); // year spec
        for (int n = Count(ref r); n > 0; n--) { r.Skip(8); SkipPString(ref r); } // times of day
        for (int n = Count(ref r); n > 0; n--) SkipPString(ref r);                // days of the week
        for (int n = Count(ref r); n > 0; n--) { r.Skip(4); SkipPString(ref r); } // seasons
    }

    private static void SkipSky(ref PacketReader r)
    {
        r.Skip(16); // tick size, light tick size
        r.Align();
        for (int groups = Count(ref r); groups > 0; groups--)
        {
            r.Skip(4); // chance of occurring
            SkipPString(ref r);
            for (int n = Count(ref r); n > 0; n--) { r.Skip(9 * 4); r.Align(); } // sky objects
            for (int n = Count(ref r); n > 0; n--)                             // sky times of day
            {
                r.Skip(11 * 4);
                r.Align();
                for (int m = Count(ref r); m > 0; m--) { r.Skip(6 * 4); r.Align(); } // replacements
            }
        }
    }

    private static void SkipSound(ref PacketReader r)
    {
        for (int n = Count(ref r); n > 0; n--)
        {
            r.Skip(4);                    // sound table id
            r.Skip(Count(ref r) * 5 * 4); // ambient sounds
        }
    }

    private static int Count(ref PacketReader r)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > r.Remaining) throw new InvalidDataException($"Implausible list length {n} at offset {r.Position - 4}.");
        return n;
    }

    /// <summary>16-bit length-prefixed string, then aligned to 4 bytes from the start of the file.</summary>
    private static void SkipPString(ref PacketReader r)
    {
        r.Skip(r.ReadUInt16());
        r.Align();
    }
}
