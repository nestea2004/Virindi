using System.Globalization;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>The functions that hand a meta whole records: spells, components, the player's other clients.</summary>
internal static partial class MetaFunctions
{
    /// <summary>"Melee", "Missile", "Wand", "None" for anything else worn, "" with nothing worn: UtilityBelt's words, and its slots (a two-handed weapon is "None").</summary>
    private static object WeaponType(MetaCall c)
    {
        uint me = c.World.Player?.Guid ?? 0;
        string found = "";
        foreach (var item in c.World.Carried.Where(o => me != 0 && (o.WielderId == me || o.Details.CurrentWieldedLocation != 0)))
        {
            found = item.Details.ValidLocations switch
            {
                EquipMask.MeleeWeapon => "Melee",
                EquipMask.MissileWeapon => "Missile",
                EquipMask.Held => "Wand",
                _ => "None",
            };
            if (found != "None") break;
        }
        return found;
    }

    private static object SpellData(MetaCall c)
    {
        var d = new MetaDict();
        if (c.World.Spell(c.UInt(0)) is not { } s) return d;
        object Flag(uint bit) => MetaValue.Bool(((uint)s.Flags & bit) != 0);
        d.Items["CasterEffect"] = (double)s.CasterEffect;
        d.Items["ComponentIds"] = new MetaList(s.Formula.Select(id => (object)(double)id));
        d.Items["Description"] = s.Description;
        d.Items["Difficulty"] = (double)s.Power;
        d.Items["Duration"] = s.Duration;
        d.Items["Family"] = (double)s.Category;
        d.Items["Flags"] = (double)(uint)s.Flags;
        d.Items["Generation"] = (double)s.FormulaVersion;
        d.Items["IconId"] = (double)s.IconId;
        d.Items["Id"] = (double)s.Id;
        // The bits Decal reads these from, under the names it gives them.
        d.Items["IsDebuff"] = Flag(0x10);
        d.Items["IsFastWindup"] = Flag(0x4000);
        d.Items["IsFellowship"] = Flag(0x2000);
        d.Items["IsIrresistible"] = Flag(0x4);
        d.Items["IsOffensive"] = Flag(0x1);
        d.Items["IsUntargetted"] = Flag(0x8);
        d.Items["Mana"] = (double)s.BaseMana;
        d.Items["Name"] = s.Name;
        d.Items["School"] = s.School switch
        {
            MagicSchool.War => "War Magic", MagicSchool.Life => "Life Magic", MagicSchool.Item => "Item Enchantment",
            MagicSchool.Creature => "Creature Enchantment", MagicSchool.Void => "Void Magic", _ => "",
        };
        d.Items["SortKey"] = (double)s.DisplayOrder;
        d.Items["Speed"] = (double)s.Economy;
        d.Items["TargetEffect"] = (double)s.TargetEffect;
        d.Items["TargetMask"] = (double)s.TargetMask;
        d.Items["Type"] = (double)(uint)s.Type;
        return d;
    }

    private static object ComponentData(MetaCall c)
    {
        var d = new MetaDict();
        if (c.World.Component(c.UInt(0)) is not { } p) return d;
        d.Items["BurnRate"] = (double)p.BurnRate;
        d.Items["GestureId"] = (double)p.Gesture;
        d.Items["GestureSpeed"] = (double)p.GestureSpeed;
        d.Items["IconId"] = (double)p.Icon;
        d.Items["Id"] = (double)p.Id;
        d.Items["Name"] = p.Name;
        d.Items["SortKey"] = (double)p.Category;
        d.Items["Type"] = p.Kind.ToString();
        d.Items["Word"] = p.Word;
        return d;
    }

    /// <summary>One entry for each other client on this PC, so they can be counted. Clients have no tags here: asking for one finds none.</summary>
    private static object NetClients(MetaCall c)
    {
        if (c.Has(0) && c.Str(0).Trim().Length > 0) return new MetaList();
        return new MetaList((Control(c)?.OtherClients ?? []).Select(name =>
        {
            var d = new MetaDict();
            d.Items["ClientId"] = name;
            return (object)d;
        }));
    }

    /// <summary>
    /// The account name's hash as UtilityBelt gives it: .NET Framework's 32-bit string hash in hexadecimal, so a
    /// meta that knows an account by it still does.
    /// </summary>
    internal static string AccountHash(string text)
    {
        unchecked
        {
            // The text two characters at a time, with the zero that ends it.
            int Pair(int i) => (i < text.Length ? text[i] : 0) | (i + 1 < text.Length ? text[i + 1] : 0) << 16;
            int a = (5381 << 16) + 5381, b = a, at = 0, left = text.Length;
            for (; left > 2; left -= 4, at += 4)
            {
                a = ((a << 5) + a + (a >> 27)) ^ Pair(at);
                b = ((b << 5) + b + (b >> 27)) ^ Pair(at + 2);
            }
            if (left > 0) a = ((a << 5) + a + (a >> 27)) ^ Pair(at);
            return (a + b * 1566083941).ToString("X", CultureInfo.InvariantCulture);
        }
    }
}
