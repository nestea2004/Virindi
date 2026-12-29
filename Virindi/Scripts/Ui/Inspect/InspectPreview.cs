using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;
using AcClient.Core.World.Appraisal;
using Godot;
using Virindi.Ui.Combat;

namespace Virindi.Ui.Inspect;

/// <summary>Dev preview ("-- --inspect-preview"): inspect cards for a made-up tunic and staff, and a chat summary, no login.</summary>
public partial class InspectPreview : Control
{
    private readonly Main _main;

    public InspectPreview(Main main) => _main = main;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Screen.Backdrop(this);
        var data = _main.Dats is null ? null : SpellData.For(_main.Dats);
        uint Find(string name) => data?.Table?.Spells.Values.FirstOrDefault(s => s.Name == name)?.Id ?? 0;
        string? Name(uint id) => data?.Spell(id)?.Name;

        var tunic = Build(0x80000001,
            new (uint, int)[]
            {
                (Prop.Int.ItemType, 0x2), (Prop.Int.ArmorLevel, 320), (AppraisalSheet.ClothingPriority, 0x1400 | 0x2000 | 0x0400),
                (Prop.Int.Value, 1800), (Prop.Int.EncumbranceVal, 650), (Prop.Int.ItemDifficulty, 50), (Prop.Int.ItemMaxMana, 3650),
                (Prop.Int.ItemCurMana, 3392), (Prop.Int.ItemSpellcraft, 200), (Prop.Int.GearDamage, 2), (Prop.Int.GearDamageResist, 1),
                (Prop.Int.GearCritDamage, 1), (Prop.Int.GearCritResist, 1), (Prop.Int.GearMaxHealth, 7), (Prop.Int.EquipmentSetId, 16),
                (Prop.Int.MaterialType, 52), (Prop.Int.ItemWorkmanship, 6), (AppraisalSheet.GemCount, 2), (AppraisalSheet.GemType, 38),
            },
            new (uint, double)[] { (Prop.Float.ManaRate, -1.0 / 30) },
            new[] { Find("Major Sprint"), Find("Legendary Invulnerability"), Find("Legendary Coordination"),
                    Find("Acid Bane Other VI") | ItemAppraisal.ActiveEnchantment, Find("Flame Bane Other VI") | ItemAppraisal.ActiveEnchantment,
                    Find("Impenetrability Other VI") | ItemAppraisal.ActiveEnchantment },
            armor: new ArmorProfile(2, 2, 2, 2, 2, 2, 1, 0.7f));

        var staff = Build(0x80000002,
            new (uint, int)[]
            {
                (Prop.Int.ItemType, 0x8000), (Prop.Int.WeaponType, 12), (Prop.Int.DamageType, 0x400), (Prop.Int.Value, 28730),
                (Prop.Int.EncumbranceVal, 50), (Prop.Int.MaterialType, 13), (Prop.Int.ItemWorkmanship, 8), (Prop.Int.ItemDifficulty, 300),
                (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 43), (Prop.Int.WieldDifficulty, 385),
                (Prop.Int.ItemMaxMana, 3423), (Prop.Int.ItemCurMana, 2998), (Prop.Int.ItemSpellcraft, 290), (Prop.Int.NumTimesTinkered, 17),
                (Prop.Int.ImbuedEffect, 0x4000), (AppraisalSheet.SlayerCreatureType, 18), (AppraisalSheet.GemCount, 4), (AppraisalSheet.GemType, 38),
            },
            new (uint, double)[]
            {
                (Prop.Float.ElementalDamageMod, 1.655), (Prop.Float.WeaponDefense, 1.71), (Prop.Float.ManaConversionMod, 0.13),
                (Prop.Float.SlayerDamageBonus, 2.2), (Prop.Float.CriticalMultiplier, 3.25), (Prop.Float.CriticalFrequency, 0.33),
                (Prop.Float.ManaRate, -1.0 / 18),
            },
            new[] { Find("Nether Bolt VII"), Find("Legendary Spirit Thirst") },
            crafter: "Gvbz", onUse: Find("Nether Bolt VII"));

        var hud = new Hud.Hud(new GameClient());
        AddChild(hud);
        hud.OnChat(new ChatLine(ChatMessageType.System, "", AppraisalText.Summary(staff, "Aquamarine Nether Staff", Name), Item: staff.Guid, ItemName: "Aquamarine Nether Staff"));

        var layer = new CanvasLayer { Layer = 3 };
        AddChild(layer);
        if (OS.GetCmdlineUserArgs().Contains("--people"))
        {
            // "--people": a player and an NPC, as ACE appraises them.
            var aerin = BuildCreature(0x50000002,
                new (uint, int)[] { (CreatureSheet.Ids.Level, 275), (CreatureSheet.Ids.HeritageGroup, 1), (CreatureSheet.Ids.Gender, 1),
                    (CreatureSheet.Ids.AllegianceRank, 8), (CreatureSheet.Ids.CharacterTitleId, 34), (CreatureSheet.Ids.NumCharacterTitles, 41),
                    (CreatureSheet.Ids.PlayerKillerStatus, 2), (CreatureSheet.Ids.Age, 1_904_400), (Prop.Int.NumDeaths, 37) },
                new (uint, string)[] { (CreatureSheet.Ids.AllegianceName, "The Silver Thorn"), (CreatureSheet.Ids.MonarchsTitle, "High King Aldren Vale"),
                    (CreatureSheet.Ids.PatronsTitle, "Knight Kessa Moonwhisper"), (CreatureSheet.Ids.Fellowship, "Crypt Runners") },
                new CreatureProfile(1210, 1450, new uint[] { 290, 280, 200, 250, 230, 220, 900, 410, 1100, 620 }));
            var ulgrim = BuildCreature(0x50000003,
                new (uint, int)[] { (CreatureSheet.Ids.Level, 50), (Prop.Int.CreatureType, 31) },
                new (uint, string)[] { (CreatureSheet.Ids.LongDesc, "A cheerful dwarf of a man who has seen more of Dereth's taverns than most have seen of Dereth.") },
                new CreatureProfile(300, 300, null), success: false);
            var p1 = new CreatureInspectWindow { Position = new Vector2(40, 20) };
            layer.AddChild(p1);
            p1.Show(aerin, "+Aerin", true, id => _main.Dats?.Titles?.Name(id) ?? $"Title {id}");
            var p2 = new CreatureInspectWindow { Position = new Vector2(460, 20) };
            layer.AddChild(p2);
            p2.Show(ulgrim, "Ulgrim the Unpleasant", false);
            hud.OnChat(new ChatLine(ChatMessageType.System, "", CreatureSheet.Summary(aerin, "+Aerin", true), Item: aerin.Guid, ItemName: "+Aerin"));
            hud.OnChat(new ChatLine(ChatMessageType.System, "", CreatureSheet.Summary(ulgrim, "Ulgrim the Unpleasant", false), Item: ulgrim.Guid, ItemName: "Ulgrim the Unpleasant"));
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--levels"))
        {
            // "--levels": things that earn XP: an Aetheria part way, a cloak at its maximum; and the first one's tooltip.
            ItemAppraisal Levelled(uint guid, int max, long unit, long xp, params (uint, int)[] ints)
            {
                var a = Build(guid, ints.Concat(new (uint, int)[] { (Prop.Int.ItemMaxLevel, max), (ItemLevel.XpStyle, 2), (Prop.Int.Value, 10000), (Prop.Int.EncumbranceVal, 50) }).ToArray(), [], []);
                (a.Int64s[ItemLevel.BaseXp], a.Int64s[ItemLevel.TotalXp]) = (unit, xp);
                return a;
            }
            var red = Levelled(0x80000003, 5, 1_000_000_000, 11_400_000_000, (Prop.Int.ItemType, 0x800), (Prop.Int.EquipmentSetId, 35));
            var cloak = Levelled(0x80000004, 5, 1_000_000_000, 31_000_000_000, (Prop.Int.ItemType, 0x4), (Prop.Int.EquipmentSetId, 80), (Prop.Int.WieldRequirements, 7), (Prop.Int.WieldDifficulty, 150));
            var w1 = new ItemInspectWindow { Position = new Vector2(40, 20) };
            layer.AddChild(w1);
            w1.Show(red, "Aetheria", null, Name);
            var w2 = new ItemInspectWindow { Position = new Vector2(460, 20) };
            layer.AddChild(w2);
            w2.Show(cloak, "Cloak", null, Name);
            var tip = new Virindi.Ui.Inventory.ItemTooltipView { Position = new Vector2(880, 20) };
            layer.AddChild(tip);
            hud.OnChat(new ChatLine(ChatMessageType.System, "", AppraisalText.Summary(red, "Aetheria", Name), Item: red.Guid, ItemName: "Aetheria"));
            tip.Show(ItemTooltips.Build(new AcClient.Core.World.WorldObject(red.Guid) { Name = "Aetheria" }, red, id => Name(id), null));
            return;
        }
        var first = new ItemInspectWindow { Position = new Vector2(40, 20) };
        layer.AddChild(first);
        first.Show(tunic, "Dragon Lord's Tunic", null, Name, id => data?.Tile(id));
        var second = new ItemInspectWindow { Position = new Vector2(720, 20) };
        layer.AddChild(second);
        if (OS.GetCmdlineUserArgs().Contains("--inscribe")) second.MayInscribe = _ => true; // "--inscribe": writing on the staff
        second.Show(staff, "Aquamarine Nether Staff", null, Name, id => data?.Tile(id));
    }

    private static ItemAppraisal BuildCreature(uint guid, (uint, int)[] ints, (uint, string)[] strings, CreatureProfile creature, bool success = true)
    {
        var flags = AppraisalFlags.IntStats | AppraisalFlags.StringStats | AppraisalFlags.CreatureProfile;
        var w = new PacketWriter();
        w.Write(guid).Write((uint)flags).Write(success ? 1u : 0u);
        w.Write((ushort)ints.Length).Write((ushort)16);
        foreach (var (k, v) in ints) w.Write(k).Write(v);
        w.Write((ushort)strings.Length).Write((ushort)8);
        foreach (var (k, v) in strings) w.Write(k).WriteString16L(v);
        w.Write(creature.Attributes is null ? 0u : 0x8u).Write(creature.Health).Write(creature.MaxHealth);
        if (creature.Attributes is { } at) foreach (uint v in at) w.Write(v);
        var r = new PacketReader(w.ToArray());
        return ItemAppraisal.Read(ref r);
    }

    private static ItemAppraisal Build(uint guid, (uint, int)[] ints, (uint, double)[] floats, uint[] spells,
        ArmorProfile? armor = null, string? crafter = null, uint onUse = 0)
    {
        var flags = AppraisalFlags.IntStats | AppraisalFlags.FloatStats | AppraisalFlags.SpellBook;
        if (crafter is not null) flags |= AppraisalFlags.StringStats;
        if (onUse != 0) flags |= AppraisalFlags.DataIdStats;
        if (armor is not null) flags |= AppraisalFlags.ArmorProfile;
        var w = new PacketWriter();
        w.Write(guid).Write((uint)flags).Write(1u);
        w.Write((ushort)ints.Length).Write((ushort)16);
        foreach (var (k, v) in ints) w.Write(k).Write(v);
        w.Write((ushort)floats.Length).Write((ushort)8);
        foreach (var (k, v) in floats) w.Write(k).Write(v);
        if (crafter is not null) { w.Write((ushort)1).Write((ushort)8); w.Write(Prop.Str.CraftsmanName).WriteString16L(crafter); }
        if (onUse != 0) { w.Write((ushort)1).Write((ushort)8); w.Write(Prop.Did.Spell).Write(onUse); }
        w.Write(spells.Length);
        foreach (uint s in spells) w.Write(s);
        if (armor is { } p) w.Write(p.Slash).Write(p.Pierce).Write(p.Bludgeon).Write(p.Cold).Write(p.Fire).Write(p.Acid).Write(p.Nether).Write(p.Lightning);
        var r = new PacketReader(w.ToArray());
        return ItemAppraisal.Read(ref r);
    }
}
