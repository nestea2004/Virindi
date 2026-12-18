using AcClient.Core.Net;

namespace AcClient.Core.Dat.Textures;

/// <summary>Ground texture settings for one terrain type (RegionDesc TerrainTex).</summary>
/// <param name="TextureId">The SurfaceTexture (0x05) to draw the ground with.</param>
/// <param name="Tiling">How many landcells one repeat of the texture spans (in the client's units).</param>
public sealed record TerrainTextureEntry(
    TerrainType Type,
    uint TextureId,
    uint Tiling,
    uint MaxVertBright, uint MinVertBright,
    uint MaxVertSaturate, uint MinVertSaturate,
    uint MaxVertHue, uint MinVertHue,
    uint DetailTiling,
    uint DetailTextureId);

/// <summary>A blend mask from the TexMerge tables: a code plus the alpha texture (0x05) to use.</summary>
public readonly record struct TerrainAlphaMap(uint Code, uint TextureId);

/// <summary>
/// The terrain texturing tables of the Region (portal.dat 0x13000000): which texture each
/// <see cref="TerrainType"/> uses, plus the corner/side/road alpha maps used to blend between them.
/// Re-parses the region bytes, skipping sky, sound and scene data to reach the TerrainDesc.
/// </summary>
public sealed class TerrainTextures
{
    private readonly TextureLibrary? _library;
    private readonly Dictionary<TerrainType, TerrainTextureEntry> _entries;

    private TerrainTextures(TextureLibrary? library, Dictionary<TerrainType, TerrainTextureEntry> entries,
        string[] names, uint[] colors, uint baseTexSize,
        TerrainAlphaMap[] corners, TerrainAlphaMap[] sides, TerrainAlphaMap[] roads)
    {
        _library = library;
        _entries = entries;
        TerrainNames = names;
        TerrainColors = colors;
        BaseTextureSize = baseTexSize;
        CornerMaps = corners;
        SideMaps = sides;
        RoadMaps = roads;
    }

    /// <summary>Terrain type names as the region lists them, indexed by type number.</summary>
    public IReadOnlyList<string> TerrainNames { get; }
    /// <summary>Map colours per terrain type (0xAARRGGBB as stored), indexed by type number.</summary>
    public IReadOnlyList<uint> TerrainColors { get; }
    /// <summary>Size in pixels the client merges terrain textures at.</summary>
    public uint BaseTextureSize { get; }
    public IReadOnlyList<TerrainAlphaMap> CornerMaps { get; }
    public IReadOnlyList<TerrainAlphaMap> SideMaps { get; }
    public IReadOnlyList<TerrainAlphaMap> RoadMaps { get; }
    public IReadOnlyDictionary<TerrainType, TerrainTextureEntry> Entries => _entries;

    /// <summary>Reads the region from the portal dat. Returns null, with a reason in <paramref name="error"/>, on failure.</summary>
    public static TerrainTextures? Load(DatDatabase portal, TextureLibrary? library, out string? error)
    {
        byte[]? data;
        try { data = portal.Read(Region.FileId); }
        catch (Exception e) { error = $"Reading the region failed: {e.Message}"; return null; }
        if (data is null) { error = "The portal dat has no Region (0x13000000)."; return null; }
        return Parse(data, library, out error);
    }

    /// <summary>Parses region bytes. Returns null, with a reason in <paramref name="error"/>, on failure.</summary>
    public static TerrainTextures? Parse(byte[] regionData, TextureLibrary? library, out string? error)
    {
        try
        {
            error = null;
            return ParseCore(regionData, library);
        }
        catch (Exception e)
        {
            error = $"Bad region data: {e.Message}";
            return null;
        }
    }

    public TerrainTextureEntry? GetEntry(TerrainType type) => _entries.GetValueOrDefault(type);

    /// <summary>The ground texture id (0x05) for a terrain type, or null if the region has none.</summary>
    public uint? GetTextureId(TerrainType type) => _entries.TryGetValue(type, out var e) ? e.TextureId : null;

    /// <summary>The decoded ground texture for a terrain type, or null (needs a library).</summary>
    public RgbaImage? GetTerrainTexture(TerrainType type) =>
        _library is not null && GetTextureId(type) is uint id ? _library.GetTexture(id) : null;

    private static TerrainTextures ParseCore(byte[] data, TextureLibrary? library)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        r.ReadUInt32(); // region number
        r.ReadUInt32(); // version
        SkipPString(ref r);

        // LandDefs: 8 dwords then the 256-entry height table.
        r.Skip(8 * 4 + 256 * 4);

        SkipGameTime(ref r);

        uint parts = r.ReadUInt32();
        if ((parts & 0x10) != 0) SkipSky(ref r);
        if ((parts & 0x01) != 0) SkipSound(ref r);
        if ((parts & 0x02) != 0) SkipScenes(ref r);

        // TerrainDesc: terrain types, then the land surface texture-merge tables.
        int typeCount = Count(ref r);
        var names = new string[typeCount];
        var colors = new uint[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            names[i] = ReadPString(ref r);
            colors[i] = r.ReadUInt32();
            r.Skip(Count(ref r) * 4); // scene type indices
        }

        uint landSurfType = r.ReadUInt32();
        if (landSurfType != 0)
            throw new NotSupportedException($"LandSurf type {landSurfType} (palette-shift terrain) is not supported.");

        uint baseTexSize = r.ReadUInt32();
        var corners = ReadAlphaMaps(ref r);
        var sides = ReadAlphaMaps(ref r);
        var roads = ReadAlphaMaps(ref r);

        var entries = new Dictionary<TerrainType, TerrainTextureEntry>();
        int texCount = Count(ref r);
        for (int i = 0; i < texCount; i++)
        {
            var type = (TerrainType)r.ReadUInt32();
            entries[type] = new TerrainTextureEntry(type,
                TextureId: r.ReadUInt32(), Tiling: r.ReadUInt32(),
                MaxVertBright: r.ReadUInt32(), MinVertBright: r.ReadUInt32(),
                MaxVertSaturate: r.ReadUInt32(), MinVertSaturate: r.ReadUInt32(),
                MaxVertHue: r.ReadUInt32(), MinVertHue: r.ReadUInt32(),
                DetailTiling: r.ReadUInt32(), DetailTextureId: r.ReadUInt32());
        }

        return new TerrainTextures(library, entries, names, colors, baseTexSize, corners, sides, roads);
    }

    private static TerrainAlphaMap[] ReadAlphaMaps(ref PacketReader r)
    {
        var maps = new TerrainAlphaMap[Count(ref r)];
        for (int i = 0; i < maps.Length; i++) maps[i] = new TerrainAlphaMap(r.ReadUInt32(), r.ReadUInt32());
        return maps;
    }

    private static void SkipGameTime(ref PacketReader r)
    {
        r.ReadDouble(); // zero time of year
        r.Skip(3 * 4);  // zero year, day length, days per year
        SkipPString(ref r); // year spec
        for (int n = Count(ref r); n > 0; n--) { r.Skip(8); SkipPString(ref r); } // times of day: start, is night, name
        for (int n = Count(ref r); n > 0; n--) SkipPString(ref r);                // days of the week
        for (int n = Count(ref r); n > 0; n--) { r.Skip(4); SkipPString(ref r); } // seasons: start date, name
    }

    private static void SkipSky(ref PacketReader r)
    {
        r.Skip(16); // tick size, light tick size (doubles)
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
                for (int m = Count(ref r); m > 0; m--) { r.Skip(6 * 4); r.Align(); } // object replacements
            }
        }
    }

    private static void SkipSound(ref PacketReader r)
    {
        for (int n = Count(ref r); n > 0; n--)
        {
            r.Skip(4); // sound table id
            r.Skip(Count(ref r) * 5 * 4); // ambient sounds
        }
    }

    private static void SkipScenes(ref PacketReader r)
    {
        for (int n = Count(ref r); n > 0; n--)
        {
            r.Skip(4); // sound table index
            r.Skip(Count(ref r) * 4); // scene ids
        }
    }

    private static int Count(ref PacketReader r)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > r.Remaining) throw new InvalidDataException($"Implausible list length {n} at offset {r.Position - 4}.");
        return n;
    }

    /// <summary>16-bit length-prefixed string, then aligned to 4 bytes from the start of the file.</summary>
    private static string ReadPString(ref PacketReader r)
    {
        int length = r.ReadUInt16();
        string s = System.Text.Encoding.Latin1.GetString(r.ReadBytes(length));
        r.Align();
        return s;
    }

    private static void SkipPString(ref PacketReader r) => ReadPString(ref r);
}
