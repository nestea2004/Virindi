using AcClient.Core.Dat;
using AcClient.Core.Net;

namespace AcClient.Core.World.Character;

/// <summary>
/// How a skill's base value comes from attributes: (Attr1 + Attr2) / Z, rounded, when X is
/// non-zero; Attr2 is 0 for single-attribute skills. W and Y are stored but unused by the game.
/// </summary>
public readonly record struct SkillFormula(uint W, uint X, uint Y, uint Z, AttributeId Attr1, AttributeId Attr2)
{
    public bool HasFormula => X != 0 && Attr1 != 0;

    /// <summary>The attribute part of a skill, from the given attribute values.</summary>
    public uint Evaluate(Func<AttributeId, uint> attribute)
    {
        if (!HasFormula) return 0;
        uint total = attribute(Attr1);
        if (Attr2 != 0) total += attribute(Attr2);
        return Z <= 1 ? total : (uint)Math.Round(total / (double)Z, MidpointRounding.AwayFromZero);
    }

    /// <summary>"(Coordination + Quickness) / 3", for tooltips.</summary>
    public string Describe()
    {
        if (!HasFormula) return "";
        string sum = Attr2 != 0 ? $"({Attr1} + {Attr2})" : Attr1.ToString();
        return Z <= 1 ? sum : $"{sum} / {Z}";
    }
}

/// <summary>One skill from the skill table: name, icon, credit costs and attribute formula.</summary>
public sealed record SkillInfo(
    uint Id,
    string Name,
    string Description,
    uint IconId,
    int TrainedCost,
    int SpecializedCost,
    uint Category,
    uint ChargenUse,
    uint MinLevel,
    SkillFormula Formula,
    double UpperBound,
    double LowerBound,
    double LearnMod)
{
    /// <summary>Usable without training (MinLevel 1): the attribute part applies even when untrained.</summary>
    public bool UsableUntrained => MinLevel == 1;

    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>The skill table (portal.dat 0x0E000004), keyed by skill id.</summary>
public sealed class SkillTable
{
    public const uint FileId = 0x0E000004;

    private readonly Dictionary<uint, SkillInfo> _skills;

    private SkillTable(Dictionary<uint, SkillInfo> skills) => _skills = skills;

    public IReadOnlyDictionary<uint, SkillInfo> Skills => _skills;
    public int Count => _skills.Count;

    public SkillInfo? Get(uint id) => _skills.GetValueOrDefault(id);

    public static SkillTable? Load(DatDatabase portal) => portal.Read(FileId) is { } data ? Parse(data) : null;

    /// <summary>File id, then a packed hash table (ushort count, ushort buckets) of skill id → SkillBase.</summary>
    public static SkillTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // file id
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var skills = new Dictionary<uint, SkillInfo>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = r.ReadUInt32();
            string description = ReadPString(ref r);
            string name = ReadPString(ref r);
            uint icon = r.ReadUInt32();
            int trained = r.ReadInt32();
            int specialized = r.ReadInt32();
            uint category = r.ReadUInt32();
            uint chargen = r.ReadUInt32();
            uint minLevel = r.ReadUInt32();
            var formula = new SkillFormula(r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(),
                (AttributeId)r.ReadUInt32(), (AttributeId)r.ReadUInt32());
            double upper = r.ReadDouble(), lower = r.ReadDouble(), learn = r.ReadDouble();
            skills[id] = new SkillInfo(id, name, description, icon, trained, specialized, category, chargen,
                minLevel, formula, upper, lower, learn);
        }
        return new SkillTable(skills);
    }

    /// <summary>A ushort length, the bytes, then padding to a 4-byte boundary.</summary>
    private static string ReadPString(ref PacketReader r)
    {
        int length = r.ReadUInt16();
        string text = Text.Encoding.GetString(r.ReadBytes(length));
        r.Align();
        return text;
    }
}
