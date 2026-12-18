using AcClient.Core.Net;
using AcClient.Core.World.Appraisal;
using Xunit;

namespace AcClient.Core.Tests.Appraisal;

public class AppraisalTests
{
    private const uint MissileWeaponMasteryOther5 = 1234;

    /// <summary>A bow as ACE writes it: ints, floats, a string, a spell and the weapon profile.</summary>
    private static byte[] Bow()
    {
        var w = new PacketWriter();
        w.Write(0x80001234u);
        w.Write((uint)(AppraisalFlags.IntStats | AppraisalFlags.FloatStats | AppraisalFlags.StringStats | AppraisalFlags.SpellBook | AppraisalFlags.WeaponProfile));
        w.Write(1u); // success
        var ints = new (uint, int)[]
        {
            (Prop.Int.ItemType, 0x100), (Prop.Int.WeaponType, 8), (Prop.Int.ElementalDamageBonus, 22), (Prop.Int.Value, 5000),
            (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 47), (Prop.Int.WieldDifficulty, 370), (Prop.Int.ItemDifficulty, 10),
            (Prop.Int.ItemMaxMana, 800), (Prop.Int.ItemCurMana, 650), (Prop.Int.MaterialType, 73),
        };
        w.Write((ushort)ints.Length).Write((ushort)16);
        foreach (var (k, v) in ints) w.Write(k).Write(v);
        w.Write((ushort)2).Write((ushort)8);
        w.Write(Prop.Float.WeaponDefense).Write(1.22);
        w.Write(Prop.Float.ManaRate).Write(-1.0 / 30);
        w.Write((ushort)1).Write((ushort)8);
        w.Write(Prop.Str.LongDesc);
        WriteString16L(w, "A bow of dark wood.");
        w.Write(2); // spells
        w.Write(MissileWeaponMasteryOther5);
        w.Write(0x80000000u | 99); // an enchantment on it
        w.Write(4u).Write(30u).Write(47u).Write(0u).Write(0.0).Write(2.75).Write(1.0).Write(20.0).Write(1.0).Write(0u);
        return w.ToArray();
    }

    private static void WriteString16L(PacketWriter w, string s)
    {
        w.Write((ushort)s.Length);
        w.Write(System.Text.Encoding.Latin1.GetBytes(s));
        int pad = (4 - (2 + s.Length) % 4) % 4;
        for (int i = 0; i < pad; i++) w.Write((byte)0);
    }

    private static ItemAppraisal Read(byte[] bytes)
    {
        var r = new PacketReader(bytes);
        var a = ItemAppraisal.Read(ref r);
        Assert.Equal(0, r.Remaining);
        return a;
    }

    private static string? Names(uint id) => id switch { MissileWeaponMasteryOther5 => "Missile Weapon Mastery Other V", 99 => "Strength Other VI", _ => null };

    [Fact]
    public void Reads_every_section()
    {
        var a = Read(Bow());
        Assert.True(a.Success);
        Assert.Equal(22, a.Int(Prop.Int.ElementalDamageBonus));
        Assert.Equal(1.22, a.Float(Prop.Float.WeaponDefense));
        Assert.Equal("A bow of dark wood.", a.String(Prop.Str.LongDesc));
        Assert.Equal(2, a.Spells.Count);
        Assert.Equal(2.75, a.Weapon!.DamageMod);
    }

    [Fact]
    public void Summary_reads_like_the_retail_one_liner()
    {
        var a = Read(Bow());
        Assert.Equal("Elysa's Aim of Shadows (Bow), +22, +175%, 22%md, Missile Weapon Mastery Other V, Missile Weapons 370, Diff 10",
            AppraisalText.Summary(a, "Elysa's Aim of Shadows", Names));
    }

    [Fact]
    public void Columns_split_physical_and_magic()
    {
        var a = Read(Bow());
        var physical = AppraisalText.Physical(a);
        Assert.Contains(physical, r => r is { Label: "Type", Value: "Bow" });
        Assert.Contains(physical, r => r is { Label: "Material", Value: "Ebony" });
        Assert.Contains(physical, r => r is { Label: "Damage Bonus", Value: "+175%" });
        Assert.Contains(physical, r => r is { Label: "Wield", Value: "Missile Weapons 370" });
        var spells = AppraisalText.Spells(a, Names);
        Assert.Equal(new SpellRow("Missile Wpn Mast. V", false, false), spells[0]);
        Assert.Equal(new SpellRow("Str. VI", false, true), spells[1]);
        var magic = AppraisalText.MagicStats(a);
        Assert.Contains(magic, r => r is { Label: "Mana", Value: "650 / 800" });
        Assert.Contains(magic, r => r is { Label: "Mana Cost", Value: "1 per 30s" });
        Assert.Equal("A bow of dark wood.", AppraisalText.Notes(a)[0]);
    }

    [Fact]
    public void Spell_names_shorten_but_stay_readable()
    {
        Assert.Equal("Leg. Coord.", AppraisalText.ShortSpellName("Legendary Coordination"));
        Assert.Equal("Fire Prot. VII", AppraisalText.ShortSpellName("Fire Protection Other VII"));
        Assert.Equal("Blood Drinker VI", AppraisalText.ShortSpellName("Blood Drinker Self VI"));
        Assert.True(AppraisalText.IsCantrip("Epic Strength"));
    }
}
