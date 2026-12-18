using AcClient.Core.Automation;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Automation.Buffs;

/// <summary>A small spell table, a character with known vitals, and an engine to tick.</summary>
internal sealed class BuffsTestKit
{
    public static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);
    private const uint Creature = 0x10, Weapon = 0x100;
    private const SpellFlags SelfBuff = SpellFlags.SelfTargeted | SpellFlags.Beneficial;

    public FakeBotHost Host { get; } = new();
    public BotEngine Engine { get; private set; } = null!;
    public DateTime Now { get; private set; } = T0;

    // Strength Self I, VI, Might of the Lugians (VII), Incantation of Strength Self (VIII); Strength Other I, VI.
    public const uint Str1 = 2, Str6 = 1328, Str7 = 2087, Str8 = 4325, StrOther1 = 1, StrOther6 = 1327;
    public const uint Armor6 = 1500, HealSelf1 = 6, HealSelf6 = 1155, HealSelf7 = 2072, HealOther6 = 1160;
    public const uint Revit3 = 3001, Revit7 = 3007, S2M3 = 3101, S2M7 = 3107, H2M7 = 3207, S2H3 = 3301;
    public const uint Impen6 = 1486, Bd6 = 1610, CreatureMastery6 = 560, RevitOther6 = 3406, DrainMana6 = 3506;

    public static Dictionary<uint, SpellInfo> Spells()
    {
        var list = new List<SpellInfo>
        {
            Spell(Str1, "Strength Self I", MagicSchool.Creature, 1, 1, SelfBuff, Creature, power: 10),
            Spell(Str6, "Strength Self VI", MagicSchool.Creature, 1, 6, SelfBuff, Creature, power: 250),
            Spell(Str7, "Might of the Lugians", MagicSchool.Creature, 1, 7, SelfBuff, Creature, power: 300),
            Spell(Str8, "Incantation of Strength Self", MagicSchool.Creature, 1, 8, SelfBuff, Creature, power: 400),
            Spell(StrOther1, "Strength Other I", MagicSchool.Creature, 1, 1, SpellFlags.Beneficial, Creature, power: 10),
            Spell(StrOther6, "Strength Other VI", MagicSchool.Creature, 1, 6, SpellFlags.Beneficial, Creature, power: 250),
            Spell(Armor6, "Armor Self VI", MagicSchool.Life, 20, 6, SelfBuff, Creature, power: 250),
            Spell(CreatureMastery6, "Creature Enchantment Mastery Self VI", MagicSchool.Creature, 30, 6, SelfBuff, Creature, power: 250),
            Spell(Impen6, "Impenetrability VI", MagicSchool.Item, 160, 6, SpellFlags.Beneficial, 0x6, power: 250),
            Spell(Bd6, "Blood Drinker Self VI", MagicSchool.Item, 40, 6, SelfBuff, Weapon, power: 250),
            Spell(HealSelf1, "Heal Self I", MagicSchool.Life, 50, 1, SelfBuff, Creature, SpellType.Boost),
            Spell(HealSelf6, "Heal Self VI", MagicSchool.Life, 50, 6, SelfBuff, Creature, SpellType.Boost),
            Spell(HealSelf7, "Adja's Intervention", MagicSchool.Life, 50, 7, SelfBuff, Creature, SpellType.Boost),
            Spell(HealOther6, "Heal Other VI", MagicSchool.Life, 50, 6, SpellFlags.Beneficial, Creature, SpellType.Boost),
            Spell(Revit3, "Revitalize Self III", MagicSchool.Life, 51, 3, SelfBuff, Creature, SpellType.Boost),
            Spell(Revit7, "Robustification", MagicSchool.Life, 51, 7, SelfBuff, Creature, SpellType.Boost),
            Spell(RevitOther6, "Revitalize Other VI", MagicSchool.Life, 51, 6, SpellFlags.Beneficial, Creature, SpellType.Boost),
            Spell(S2M3, "Stamina to Mana Self III", MagicSchool.Life, 52, 3, SelfBuff, Creature, SpellType.Transfer),
            Spell(S2M7, "Meditative Trance", MagicSchool.Life, 52, 7, SelfBuff, Creature, SpellType.Transfer),
            Spell(H2M7, "Health to Mana Self VII", MagicSchool.Life, 53, 7, SelfBuff, Creature, SpellType.Transfer),
            Spell(S2H3, "Stamina to Health Self III", MagicSchool.Life, 54, 3, SelfBuff, Creature, SpellType.Transfer),
            Spell(DrainMana6, "Drain Mana Other VI", MagicSchool.Life, 55, 6, SpellFlags.None, Creature, SpellType.Transfer),
        };
        return list.ToDictionary(s => s.Id);
    }

    public static SpellInfo Spell(uint id, string name, MagicSchool school, uint category, int level, SpellFlags flags, uint targets,
        SpellType type = SpellType.Enchantment, uint power = 0) =>
        new(id, name, "", school, 0, category, flags, 10, power, type, targets, 0, level, Array.Empty<uint>());

    public BuffsTestKit(params BotModule[] modules)
    {
        Host.SpellTable = Spells();
        Host.Spellbook.Reset(Host.SpellTable.Keys, Array.Empty<IReadOnlyList<uint>>());
        SetVitals(100, 100, 100);
        Engine = new BotEngine(Host, modules);
    }

    /// <summary>Vitals out of 100 each.</summary>
    public void SetVitals(uint health, uint stamina, uint mana)
    {
        var sheet = Host.Sheet;
        sheet.VitalRanks[0] = sheet.VitalRanks[1] = sheet.VitalRanks[2] = 100;
        sheet.VitalCurrent[0] = health;
        sheet.VitalCurrent[1] = stamina;
        sheet.VitalCurrent[2] = mana;
    }

    public void Forget(params uint[] spells)
    {
        foreach (var s in spells) Host.Spellbook.Forget(s);
    }

    /// <summary>Puts a beneficial enchantment of <paramref name="spellId"/> on the player with <paramref name="secondsLeft"/>.</summary>
    public void Buff(uint spellId, double secondsLeft)
    {
        var s = Host.SpellTable[spellId];
        Host.Enchantments.Update(new Enchantment((ushort)spellId, 1, (ushort)s.Category, s.Power, 0, secondsLeft, FakeBotHost.Me,
            Enchantment.BeneficialFlag, 0, 1, 0));
    }

    public WorldObject Carry(uint guid, string name, ItemType type = ItemType.Misc) =>
        Host.Add(new WorldObject(guid) { Name = name, Type = type, ContainerId = FakeBotHost.Me });

    public void Start() => Engine.Start();

    /// <summary>Ticks the engine <paramref name="times"/> times, 0.25 s apart.</summary>
    public void Tick(int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            Now += TimeSpan.FromSeconds(0.25);
            Engine.Tick(Now);
        }
    }

    public void Advance(TimeSpan t) => Now += t;

    /// <summary>The casts sent so far, as spell ids.</summary>
    public List<uint> Casts() => Host.Sent.Where(s => s.StartsWith("Cast ")).Select(s => uint.Parse(s.Split(' ')[1])).ToList();

    public void ClearSent() => Host.Sent.Clear();
}
