using AcClient.Core.Net;

namespace AcClient.Core.Dat.Sky;

/// <summary>A named hour of the Derethian day (GameTime TimeOfDay): starts at a day fraction.</summary>
public sealed record TimeOfDayName(float Start, bool IsNight, string Name);

/// <summary>A season of the Derethian year, starting on a day of the year.</summary>
public sealed record SeasonName(uint StartDay, string Name);

/// <summary>The Region's calendar (GameTime): day length, year layout and the names of hours, weekdays and seasons.</summary>
public sealed record GameTimeDesc(
    double ZeroTimeOfYear,
    uint ZeroYear,
    float DayLength,
    uint DaysPerYear,
    string YearSpec,
    IReadOnlyList<TimeOfDayName> TimesOfDay,
    IReadOnlyList<string> DaysOfWeek,
    IReadOnlyList<SeasonName> Seasons);

/// <summary>
/// One sky object of a day group (SkyObject): a GfxObj drawn around the camera between two day
/// fractions, turning from <see cref="BeginAngle"/> to <see cref="EndAngle"/> (degrees) across
/// that window, its texture scrolling by <see cref="TexVelocityX"/>/<see cref="TexVelocityY"/>.
/// </summary>
public sealed record SkyObjectDesc(
    float BeginTime, float EndTime,
    float BeginAngle, float EndAngle,
    float TexVelocityX, float TexVelocityY,
    uint GfxObjId, uint ParticleEmitterId, uint Properties)
{
    /// <summary>True when the object is shown for the whole day (no window).</summary>
    public bool AlwaysVisible => BeginTime == EndTime;
}

/// <summary>A keyframe's override for one sky object (SkyObjectReplace): model swap, extra rotation, fading and brightness.</summary>
public sealed record SkyObjectReplace(uint ObjectIndex, uint GfxObjId, float Rotate, float Transparent, float Luminosity, float MaxBright);

/// <summary>
/// A lighting keyframe of a day group (SkyTimeOfDay), from <see cref="Begin"/> (day fraction) until
/// the next keyframe: the sun light (brightness, heading and pitch in degrees, colour), ambient
/// light, world fog and per-object overrides. Colours are 0x00RRGGBB.
/// </summary>
public sealed record SkyKeyframe(
    float Begin,
    float DirBright, float DirHeading, float DirPitch, uint DirColor,
    float AmbBright, uint AmbColor,
    float MinWorldFog, float MaxWorldFog, uint WorldFogColor, uint WorldFog,
    IReadOnlyList<SkyObjectReplace> Replacements);

/// <summary>One sky variant (DayGroup), picked for a day with probability <see cref="ChanceOfOccur"/>.</summary>
public sealed record DayGroup(float ChanceOfOccur, string Name, IReadOnlyList<SkyObjectDesc> SkyObjects, IReadOnlyList<SkyKeyframe> Keyframes);

/// <summary>
/// The sky and calendar parts of the Region (portal.dat 0x13000000): GameTime and SkyDesc.
/// <see cref="DayGroups"/> is empty when the region has no SkyDesc.
/// </summary>
public sealed class RegionSky
{
    private RegionSky(GameTimeDesc time, double tickSize, double lightTickSize, DayGroup[] groups)
    {
        Time = time;
        TickSize = tickSize;
        LightTickSize = lightTickSize;
        DayGroups = groups;
    }

    public GameTimeDesc Time { get; }
    /// <summary>How often (seconds) the client updates sky objects.</summary>
    public double TickSize { get; }
    /// <summary>How often (seconds) the client updates the lighting.</summary>
    public double LightTickSize { get; }
    public IReadOnlyList<DayGroup> DayGroups { get; }

    /// <summary>Reads the region from the portal dat. Returns null, with a reason in <paramref name="error"/>, on failure.</summary>
    public static RegionSky? Load(DatDatabase portal, out string? error)
    {
        try
        {
            var data = portal.Read(Region.FileId);
            if (data is null) { error = "The portal dat has no Region (0x13000000)."; return null; }
            error = null;
            return Parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IOException or IndexOutOfRangeException)
        {
            error = $"Bad region sky data: {e.Message}";
            return null;
        }
    }

    /// <summary>Parses region bytes up to the end of the SkyDesc.</summary>
    public static RegionSky Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        r.ReadUInt32(); // region number
        r.ReadUInt32(); // version
        ReadPString(ref r); // name
        r.Skip(8 * 4 + 256 * 4); // LandDefs: 8 dwords, then the height table

        var time = ReadGameTime(ref r);

        uint parts = r.ReadUInt32();
        if ((parts & 0x10) == 0) return new RegionSky(time, 0, 0, []);

        double tick = r.ReadDouble();
        double lightTick = r.ReadDouble();
        r.Align();
        var groups = new DayGroup[Count(ref r)];
        for (int g = 0; g < groups.Length; g++) groups[g] = ReadDayGroup(ref r);
        return new RegionSky(time, tick, lightTick, groups);
    }

    private static GameTimeDesc ReadGameTime(ref PacketReader r)
    {
        double zeroTime = r.ReadDouble();
        uint zeroYear = r.ReadUInt32();
        float dayLength = r.ReadSingle();
        uint daysPerYear = r.ReadUInt32();
        string yearSpec = ReadPString(ref r);

        var hours = new TimeOfDayName[Count(ref r)];
        for (int i = 0; i < hours.Length; i++)
        {
            float start = r.ReadSingle();
            bool night = r.ReadUInt32() == 1;
            hours[i] = new TimeOfDayName(start, night, ReadPString(ref r));
        }
        var days = new string[Count(ref r)];
        for (int i = 0; i < days.Length; i++) days[i] = ReadPString(ref r);
        var seasons = new SeasonName[Count(ref r)];
        for (int i = 0; i < seasons.Length; i++)
        {
            uint start = r.ReadUInt32();
            seasons[i] = new SeasonName(start, ReadPString(ref r));
        }
        return new GameTimeDesc(zeroTime, zeroYear, dayLength, daysPerYear, yearSpec, hours, days, seasons);
    }

    private static DayGroup ReadDayGroup(ref PacketReader r)
    {
        float chance = r.ReadSingle();
        string name = ReadPString(ref r);

        var objects = new SkyObjectDesc[Count(ref r)];
        for (int i = 0; i < objects.Length; i++)
        {
            objects[i] = new SkyObjectDesc(
                BeginTime: r.ReadSingle(), EndTime: r.ReadSingle(),
                BeginAngle: r.ReadSingle(), EndAngle: r.ReadSingle(),
                TexVelocityX: r.ReadSingle(), TexVelocityY: r.ReadSingle(),
                GfxObjId: r.ReadUInt32(), ParticleEmitterId: r.ReadUInt32(), Properties: r.ReadUInt32());
            r.Align();
        }

        var keyframes = new SkyKeyframe[Count(ref r)];
        for (int i = 0; i < keyframes.Length; i++)
        {
            float begin = r.ReadSingle();
            float dirBright = r.ReadSingle(), dirHeading = r.ReadSingle(), dirPitch = r.ReadSingle();
            uint dirColor = r.ReadUInt32();
            float ambBright = r.ReadSingle();
            uint ambColor = r.ReadUInt32();
            float minFog = r.ReadSingle(), maxFog = r.ReadSingle();
            uint fogColor = r.ReadUInt32(), fogMode = r.ReadUInt32();
            r.Align();

            var replacements = new SkyObjectReplace[Count(ref r)];
            for (int k = 0; k < replacements.Length; k++)
            {
                replacements[k] = new SkyObjectReplace(r.ReadUInt32(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                r.Align();
            }
            keyframes[i] = new SkyKeyframe(begin, dirBright, dirHeading, dirPitch, dirColor, ambBright, ambColor,
                minFog, maxFog, fogColor, fogMode, replacements);
        }
        Array.Sort(keyframes, (a, b) => a.Begin.CompareTo(b.Begin));
        return new DayGroup(chance, name, objects, keyframes);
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
        string s = System.Text.Encoding.ASCII.GetString(r.ReadBytes(r.ReadUInt16()));
        r.Align();
        return s;
    }
}
