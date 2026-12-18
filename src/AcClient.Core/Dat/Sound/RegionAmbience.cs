using AcClient.Core.Net;

namespace AcClient.Core.Dat.Sound;

/// <summary>
/// One ambient sound of a landscape area (RegionDesc AmbientSoundDesc): a sound type from the
/// area's sound table, its volume, and how often it plays.
/// </summary>
/// <param name="BaseChance">0 for a continuous loop; otherwise the chance it plays each time it is due.</param>
/// <param name="MinRate">Shortest wait between plays, in seconds (random sounds).</param>
/// <param name="MaxRate">Longest wait between plays, in seconds (random sounds).</param>
public readonly record struct AmbientSound(SoundType Type, float Volume, float BaseChance, float MinRate, float MaxRate)
{
    public bool IsContinuous => BaseChance == 0;
}

/// <summary>An ambient set (RegionDesc AmbientSTBDesc): a SoundTable (0x20) and the ambient sounds drawn from it.</summary>
public sealed record AmbientSet(int Index, uint SoundTableId, IReadOnlyList<AmbientSound> Sounds);

/// <summary>
/// The landscape ambience of the Region (portal.dat 0x13000000). The SoundDesc lists ambient sets;
/// each scene type names one by index, and each terrain type has 32 scene-type slots that a
/// terrain vertex's scenery index selects from (as for scenery).
/// </summary>
public sealed class RegionAmbience
{
    private RegionAmbience(AmbientSet[] sets, uint[] sceneTypeSets, uint[][] terrainSceneTypes, string[] terrainNames)
    {
        Sets = sets;
        SceneTypeSets = sceneTypeSets;
        TerrainSceneTypes = terrainSceneTypes;
        TerrainNames = terrainNames;
    }

    public IReadOnlyList<AmbientSet> Sets { get; }
    /// <summary>The ambient set index of each scene type (may be out of range: no ambience).</summary>
    public IReadOnlyList<uint> SceneTypeSets { get; }
    /// <summary>Scene type numbers per terrain type, indexed [terrain type][scenery index].</summary>
    public IReadOnlyList<uint[]> TerrainSceneTypes { get; }
    public IReadOnlyList<string> TerrainNames { get; }

    /// <summary>The ambient set for a terrain vertex (terrain type and 5-bit scenery index), or null.</summary>
    public AmbientSet? ForVertex(int terrainType, int sceneryIndex)
    {
        if ((uint)terrainType >= TerrainSceneTypes.Count) return null;
        var slots = TerrainSceneTypes[terrainType];
        if ((uint)sceneryIndex >= slots.Length) return null;
        return ForSceneType(slots[sceneryIndex]);
    }

    /// <summary>The ambient set at a landblock-local point (metres), from its nearest terrain vertex.</summary>
    public AmbientSet? At(Landblock block, float localX, float localY)
    {
        int x = Math.Clamp((int)MathF.Round(localX / Landblock.CellSize), 0, Landblock.VerticesPerSide - 1);
        int y = Math.Clamp((int)MathF.Round(localY / Landblock.CellSize), 0, Landblock.VerticesPerSide - 1);
        ushort word = block.Terrain[x * Landblock.VerticesPerSide + y];
        return ForVertex((word >> 2) & 0x1F, word >> 11);
    }

    public AmbientSet? ForSceneType(uint sceneType) =>
        sceneType < SceneTypeSets.Count && SceneTypeSets[(int)sceneType] is var set && set < Sets.Count ? Sets[(int)set] : null;

    /// <summary>
    /// The usual ambient set of a terrain type: the one most of its scene slots use (ignoring
    /// silent sets). Null when the terrain has no ambience.
    /// </summary>
    public AmbientSet? ForTerrain(int terrainType)
    {
        if ((uint)terrainType >= TerrainSceneTypes.Count) return null;
        return TerrainSceneTypes[terrainType]
            .Select(ForSceneType)
            .Where(s => s is { Sounds.Count: > 0 })
            .GroupBy(s => s!.Index)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.First())
            .FirstOrDefault();
    }

    /// <summary>Parses the region bytes, stepping over LandDefs, GameTime and SkyDesc.</summary>
    public static RegionAmbience Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.Skip(12); // id, region number, version
        SkipPString(ref r);
        r.Skip(8 * 4 + 256 * 4); // LandDefs: 8 dwords, then the height table
        SkipGameTime(ref r);

        uint parts = r.ReadUInt32();
        if ((parts & 0x10) != 0) SkipSky(ref r);

        var sets = Array.Empty<AmbientSet>();
        if ((parts & 0x01) != 0)
        {
            sets = new AmbientSet[Count(ref r)];
            for (int i = 0; i < sets.Length; i++)
            {
                uint table = r.ReadUInt32();
                var sounds = new AmbientSound[Count(ref r)];
                for (int s = 0; s < sounds.Length; s++)
                    sounds[s] = new AmbientSound((SoundType)r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                sets[i] = new AmbientSet(i, table, sounds);
            }
        }

        var sceneSets = Array.Empty<uint>();
        if ((parts & 0x02) != 0)
        {
            sceneSets = new uint[Count(ref r)];
            for (int i = 0; i < sceneSets.Length; i++)
            {
                sceneSets[i] = r.ReadUInt32();
                r.Skip(Count(ref r) * 4); // scene ids
            }
        }

        int terrainCount = Count(ref r);
        var terrain = new uint[terrainCount][];
        var names = new string[terrainCount];
        for (int i = 0; i < terrainCount; i++)
        {
            int length = r.ReadUInt16();
            names[i] = System.Text.Encoding.Latin1.GetString(r.ReadBytes(length));
            r.Align();
            r.ReadUInt32(); // map colour
            terrain[i] = new uint[Count(ref r)];
            for (int s = 0; s < terrain[i].Length; s++) terrain[i][s] = r.ReadUInt32();
        }

        return new RegionAmbience(sets, sceneSets, terrain, names);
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
