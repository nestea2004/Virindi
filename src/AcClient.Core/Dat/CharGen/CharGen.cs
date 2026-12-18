using System.Numerics;
using AcClient.Core.Net;
using AcClient.Core.World.Appearance;

namespace AcClient.Core.Dat.CharGen;

/// <summary>A place new characters can start: a town name and its spawn points.</summary>
public sealed record StarterArea(string Name, IReadOnlyList<StartLocation> Locations);

public readonly record struct StartLocation(uint Cell, Vector3 Origin, Quaternion Orientation);

/// <summary>A skill a heritage can raise at creation: its cost to train and to specialize (credits).</summary>
public readonly record struct SkillCost(uint Skill, int TrainCost, int SpecializeCost);

/// <summary>A starting profession (Swordsman, Life Caster...): default attributes and skills.</summary>
public sealed record CharTemplate(string Name, uint Icon, uint Title, uint Strength, uint Endurance, uint Coordination,
    uint Quickness, uint Focus, uint Self, IReadOnlyList<uint> TrainedSkills, IReadOnlyList<uint> SpecializedSkills);

public sealed record HairStyle(uint Icon, bool Bald, uint AlternateSetup, ObjDesc Look);
public sealed record EyeStrip(uint Icon, uint IconBald, ObjDesc Look, ObjDesc LookBald);
public sealed record FaceStrip(uint Icon, ObjDesc Look);

/// <summary>A starting clothing choice: its name, clothing table (0x10…) and item class.</summary>
public sealed record Gear(string Name, uint ClothingTable, uint Weenie);

/// <summary>One gender of a heritage: its model and every look the creation screen offers.</summary>
public sealed record SexOptions(
    uint Id, string Name, uint Scale, uint Setup, uint SoundTable, uint Icon, uint BasePalette, uint SkinPaletteSet,
    uint PhysicsTable, uint MotionTable, uint CombatTable, ObjDesc BaseLook,
    IReadOnlyList<uint> HairColors, IReadOnlyList<HairStyle> HairStyles, IReadOnlyList<uint> EyeColors,
    IReadOnlyList<EyeStrip> Eyes, IReadOnlyList<FaceStrip> Noses, IReadOnlyList<FaceStrip> Mouths,
    IReadOnlyList<Gear> Headgear, IReadOnlyList<Gear> Shirts, IReadOnlyList<Gear> Pants, IReadOnlyList<Gear> Footwear,
    IReadOnlyList<uint> ClothingColors);

/// <summary>A heritage (Aluvian, Gharu'ndim, Sho...): credits, towns, skill costs, templates, genders.</summary>
public sealed record Heritage(
    uint Id, string Name, uint Icon, uint Setup, uint EnvironmentSetup, int AttributeCredits, int SkillCredits,
    IReadOnlyList<int> PrimaryStartAreas, IReadOnlyList<int> SecondaryStartAreas, IReadOnlyList<SkillCost> Skills,
    IReadOnlyList<CharTemplate> Templates, IReadOnlyList<SexOptions> Genders);

/// <summary>
/// The character generation table (portal file 0x0E000002): starting towns and, per heritage,
/// everything the creation screen offers.
/// </summary>
public sealed record CharGenData(IReadOnlyList<StarterArea> StarterAreas, IReadOnlyList<Heritage> Heritages)
{
    public const uint FileId = 0x0E000002;

    public static CharGenData? Load(DatDatabase portal) => portal.Read(FileId) is { } data ? Parse(data) : null;

    public static CharGenData Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        r.ReadUInt32(); // the id again
        var areas = List(ref r, static (ref PacketReader r) =>
            new StarterArea(Str(ref r), List(ref r, ReadLocation)));
        r.ReadByte(); // 0x01
        int count = (int)Compressed(ref r);
        var heritages = new List<Heritage>(count);
        for (int i = 0; i < count; i++)
        {
            uint key = r.ReadUInt32();
            heritages.Add(ReadHeritage(ref r, key));
        }
        return new CharGenData(areas, heritages);
    }

    /// <summary>A cell, an origin, and a rotation stored w first (w, x, y, z).</summary>
    private static StartLocation ReadLocation(ref PacketReader r)
    {
        uint cell = r.ReadUInt32();
        var origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float w = r.ReadSingle(), x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        return new StartLocation(cell, origin, new Quaternion(x, y, z, w));
    }

    private static Heritage ReadHeritage(ref PacketReader r, uint id)
    {
        string name = Str(ref r);
        uint icon = r.ReadUInt32(), setup = r.ReadUInt32(), environment = r.ReadUInt32();
        int attributes = (int)r.ReadUInt32(), skills = (int)r.ReadUInt32();
        var primary = List(ref r, static (ref PacketReader r) => r.ReadInt32());
        var secondary = List(ref r, static (ref PacketReader r) => r.ReadInt32());
        var skillCosts = List(ref r, static (ref PacketReader r) => new SkillCost(r.ReadUInt32(), r.ReadInt32(), r.ReadInt32()));
        var templates = List(ref r, static (ref PacketReader r) => new CharTemplate(Str(ref r), r.ReadUInt32(), r.ReadUInt32(),
            r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(),
            List(ref r, static (ref PacketReader r) => r.ReadUInt32()), List(ref r, static (ref PacketReader r) => r.ReadUInt32())));
        r.ReadByte(); // 0x01
        int genders = (int)Compressed(ref r);
        var sexes = new List<SexOptions>(genders);
        for (int i = 0; i < genders; i++)
        {
            uint key = r.ReadUInt32();
            sexes.Add(ReadSex(ref r, key));
        }
        return new Heritage(id, name, icon, setup, environment, attributes, skills, primary, secondary, skillCosts, templates, sexes);
    }

    private static SexOptions ReadSex(ref PacketReader r, uint id)
    {
        string name = Str(ref r);
        uint scale = r.ReadUInt32(), setup = r.ReadUInt32(), sound = r.ReadUInt32(), icon = r.ReadUInt32();
        uint basePalette = r.ReadUInt32(), skin = r.ReadUInt32(), physics = r.ReadUInt32(), motion = r.ReadUInt32(), combat = r.ReadUInt32();
        var baseLook = DatObjDesc(ref r);
        var hairColors = List(ref r, static (ref PacketReader r) => r.ReadUInt32());
        var hairStyles = List(ref r, static (ref PacketReader r) => new HairStyle(r.ReadUInt32(), r.ReadByte() != 0, r.ReadUInt32(), DatObjDesc(ref r)));
        var eyeColors = List(ref r, static (ref PacketReader r) => r.ReadUInt32());
        var eyes = List(ref r, static (ref PacketReader r) => new EyeStrip(r.ReadUInt32(), r.ReadUInt32(), DatObjDesc(ref r), DatObjDesc(ref r)));
        var noses = List(ref r, static (ref PacketReader r) => new FaceStrip(r.ReadUInt32(), DatObjDesc(ref r)));
        var mouths = List(ref r, static (ref PacketReader r) => new FaceStrip(r.ReadUInt32(), DatObjDesc(ref r)));
        var head = List(ref r, ReadGear);
        var shirts = List(ref r, ReadGear);
        var pants = List(ref r, ReadGear);
        var feet = List(ref r, ReadGear);
        var colors = List(ref r, static (ref PacketReader r) => r.ReadUInt32());
        return new SexOptions(id, name, scale, setup, sound, icon, basePalette, skin, physics, motion, combat, baseLook,
            hairColors, hairStyles, eyeColors, eyes, noses, mouths, head, shirts, pants, feet, colors);
    }

    private static Gear ReadGear(ref PacketReader r) => new(Str(ref r), r.ReadUInt32(), r.ReadUInt32());

    /// <summary>The dat's ObjDesc: aligned, then the same layout as the network's ModelData (marker 0x11, counts, packed ids, align).</summary>
    public static ObjDesc DatObjDesc(ref PacketReader r)
    {
        r.Align();
        return ObjDesc.Read(ref r);
    }

    private delegate T Item<T>(ref PacketReader r);

    private static List<T> List<T>(ref PacketReader r, Item<T> item)
    {
        int n = (int)Compressed(ref r);
        var list = new List<T>(Math.Min(n, 4096));
        for (int i = 0; i < n; i++) list.Add(item(ref r));
        return list;
    }

    /// <summary>A compressed count: one byte below 0x80, two with the top bits 10, else four.</summary>
    public static uint Compressed(ref PacketReader r)
    {
        byte b0 = r.ReadByte();
        if ((b0 & 0x80) == 0) return b0;
        byte b1 = r.ReadByte();
        if ((b0 & 0x40) == 0) return (uint)(((b0 & 0x7F) << 8) | b1);
        ushort s = r.ReadUInt16();
        return (uint)(((((b0 & 0x3F) << 8) | b1) << 16) | s);
    }

    /// <summary>A string with a 7-bit-encoded length (one byte for short names), Latin-1.</summary>
    private static string Str(ref PacketReader r)
    {
        int length = 0, shift = 0;
        byte b;
        do { b = r.ReadByte(); length |= (b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0);
        var bytes = r.ReadBytes(length);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }
}
