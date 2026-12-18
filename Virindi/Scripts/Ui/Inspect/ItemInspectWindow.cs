using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Inspect;

/// <summary>
/// The examine window for an item (AC++'s examine, item): the name in the title bar; then rows
/// (Value, Burden, Workmanship, material, armour level and protections, damage, speed and
/// bonuses, ratings, mana, requirements), then the item's prose as paragraphs (properties,
/// spells, enchantments on it, notes, description). Rows are green when good, red for a weak
/// protection or an unmet requirement. Virindi's own: the kind in the title bar's tooltip and
/// the spells' own icons on hover. It refreshes when a newer appraisal arrives.
/// </summary>
public partial class ItemInspectWindow : ExamineWindow
{
    /// <summary>The object shown (its guid), or 0.</summary>
    public uint Shown { get; private set; }

    /// <summary>Shows an appraisal. <paramref name="spellName"/> and <paramref name="spellIcon"/> look spells up by id.</summary>
    public void Show(ItemAppraisal a, string name, Texture2D? icon, Func<uint, string?> spellName, Func<uint, Texture2D?>? spellIcon = null)
    {
        Shown = a.Guid;
        Begin();
        Title = name;
        TooltipText = AppraisalSheet.Coverage(a) ?? AppraisalText.Kind(a);
        Gap(17);
        if (!a.Success) Row("Appraisal", "Failed, details hidden", HoverCard.Red);

        if (a.Int(Prop.Int.Value) is int value) Row("Value", value.ToString("N0"));
        if (a.Int(Prop.Int.EncumbranceVal) is int burden) Row("Burden", burden.ToString("N0"));
        if (a.Int(Prop.Int.ItemWorkmanship) is int w and > 0) Row("Workmanship", $"{AppraisalSheet.WorkmanshipWord(w)} ({w})");
        if (a.Int(Prop.Int.MaterialType) is int m and > 0) Row("Material", AppraisalText.MaterialName(m));

        // Armour: its level and how it holds against each damage type.
        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0)
        {
            Row("Armor Level", al.ToString());
            foreach (var p in AppraisalSheet.Protections(a))
                Row(p.Element, $"{p.Word} ({p.Value})", p.Mod < 0.8f ? HoverCard.Red : p.Mod >= 1.2f ? null : Acpp.Ink, tooltip: $"{p.Element}: {p.Word} ({p.Mod:0.##}x)");
        }

        var weapon = a.Weapon;
        var type = (AcClient.Core.World.ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);
        if (AppraisalSheet.CasterBonus(a) is { } caster)
        {
            Row($"{caster.Element} Damage vs. Monsters", $"+{caster.VsMonsters * 100:0.#}%");
            Row($"{caster.Element} Damage vs. Players", $"+{caster.VsPlayers * 100:0.#}%");
        }
        else if (weapon is not null && type.HasFlag(AcClient.Core.World.ItemType.MeleeWeapon) && weapon.Damage > 0)
        {
            string element = AppraisalSheet.ElementName(weapon.DamageType);
            Row($"{(element == "Elemental" ? "" : element + " ")}Damage", $"{weapon.Damage * (1 - weapon.Variance):0.#} - {weapon.Damage}");
        }
        else if (weapon is not null && type.HasFlag(AcClient.Core.World.ItemType.MissileWeapon))
        {
            if (weapon.DamageMod > 1) Row("Damage Bonus", $"+{(weapon.DamageMod - 1) * 100:0}%");
            if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and > 0) Row("Elemental Damage", $"+{elemental}");
        }
        if (weapon is { Speed: > 0 }) Row("Speed", $"{weapon.Speed}");
        if (weapon is { Offense: > 1 }) Row("Attack", $"+{(weapon.Offense - 1) * 100:0.#}%");
        if (a.Float(Prop.Float.WeaponDefense) is double md and > 1) Row("Melee Defense", $"+{(md - 1) * 100:0.#}%");
        if (a.Float(Prop.Float.WeaponMissileDefense) is double mi and > 1) Row("Missile Defense", $"+{(mi - 1) * 100:0.#}%");
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mg and > 1) Row("Magic Defense", $"+{(mg - 1) * 100:0.#}%");
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and > 0) Row("Mana Conversion", $"+{mc * 100:0}%");

        foreach (var (label, rating) in AppraisalSheet.Ratings(a)) Row($"{label} Rating", rating.ToString());
        if (a.Int(Prop.Int.GearMaxHealth) is int vitality and > 0) Row("Vitality", $"+{vitality}");

        int maxMana = a.Int(Prop.Int.ItemMaxMana) ?? 0;
        if (maxMana > 0) Row("Mana", $"{a.Int(Prop.Int.ItemCurMana) ?? 0:N0}/{maxMana:N0}");
        if (a.Int(Prop.Int.ItemSpellcraft) is int craft and > 0) Row("Spellcraft", craft.ToString());

        foreach (var r in AppraisalSheet.Requirements(a)) Row(r.Text, r.Value);

        // Prose under the rows, as AC++ writes it.
        Gap(1);
        if (AppraisalSheet.Coverage(a) is { } coverage) Paragraph(coverage + ".");
        var properties = AppraisalSheet.Properties(a);
        if (properties.Count > 0) Paragraph(string.Join("\n", properties.Select(p => p.Value == "" ? p.Name : $"{p.Name}: {p.Value}")));
        var spells = AppraisalSheet.Spells(a, spellName);
        if (spells.Count > 0) Paragraph("Spells: " + string.Join(", ", spells.Select(s => s.Name)));
        if (maxMana > 0 && AppraisalSheet.ManaCost(a) is { } cost) Paragraph(cost);
        var (count, summary) = AppraisalSheet.Enchantments(a, spellName);
        if (count > 0) Paragraph($"Enchantments ({count}): {summary}", Acpp.Green);
        var tags = AppraisalSheet.Tags(a);
        if (tags.Count > 0) Paragraph(string.Join(", ", tags));
        foreach (string note in AppraisalText.Notes(a).Where(n => !n.StartsWith("Made by"))) Paragraph(note);
        foreach (string note in AppraisalText.Notes(a).Where(n => n.StartsWith("Made by"))) Paragraph(note, Acpp.Muted);

        Visible = true;
    }
}
