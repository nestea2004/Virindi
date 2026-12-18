using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// The hover card for a spell, as AC++ draws it (layouts/windows/hover_card/spell.json): the
/// spell's icon on its plate, the name bold 17 gold, the school under it; a fading rule; the
/// value rows (level, difficulty, base mana, target); a rule; the spell's text. Virindi's own
/// status line (low mana, not known), footer and key hint follow in muted 14 lines, as the card's
/// ingredients line does. <c>held</c> is the card while the row is held: the same without shadows.
/// Built fresh for each hover from <c>_MakeCustomTooltip</c>; it clears the tooltip popup's own frame.
/// </summary>
public static class SpellTooltip
{
    /// <summary>The card for <paramref name="spell"/>; <paramref name="keyHint"/> and <paramref name="usability"/> add the footer lines.</summary>
    public static Control Build(SpellInfo spell, Texture2D? icon, string keyHint = "", SpellUsability usability = SpellUsability.Ready, string footer = "", bool held = false)
    {
        bool shadow = !held;
        var card = HoverCard.Card();
        var stack = HoverCard.Stack();
        card.AddChild(stack);

        stack.AddChild(HoverCard.Head(icon, spell.Name, HoverCard.Gold, SchoolTitle(spell.School), shadow: shadow));
        stack.AddChild(HoverCard.Rule(fade: true, above: 9, below: 8));

        var rows = new List<(string, string)>();
        if (spell.Level > 0) rows.Add(("Level", SpellText.Roman(spell.Level)));
        if (spell.Power > 0) rows.Add(("Difficulty", spell.Power.ToString("N0")));
        rows.Add(("Base Mana", spell.BaseMana > 0 ? spell.BaseMana.ToString("N0") : "None"));
        string targets = SpellText.Targets(spell);
        if (targets != "") rows.Add(("Target", targets));
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) stack.AddChild(HoverCard.Gap(HoverCard.RowGap));
            stack.AddChild(HoverCard.Row(rows[i].Item1, rows[i].Item2, shadow: shadow));
        }

        var notes = new List<(string Text, Color Colour)>();
        switch (usability)
        {
            case SpellUsability.LowMana: notes.Add(("Not enough mana (Mana Conversion may lower the cost)", HoverCard.Red)); break;
            case SpellUsability.NotKnown: notes.Add(("You do not know this spell", HoverCard.Red)); break;
        }
        if (footer != "") notes.Add((footer, HoverCard.Muted));
        if (keyHint != "") notes.Add(($"Key: {keyHint}", HoverCard.Muted));

        if (spell.Description != "" || notes.Count > 0)
        {
            stack.AddChild(HoverCard.Rule(above: 10, below: 8));
            if (spell.Description != "") stack.AddChild(HoverCard.Paragraph(spell.Description, HoverCard.Ink, shadow: shadow));
            foreach (var (text, colour) in notes)
            {
                stack.AddChild(HoverCard.Gap(spell.Description != "" || text != notes[0].Text ? 3 : 0));
                stack.AddChild(HoverCard.Paragraph(text, colour, 14, shadow));
            }
        }
        return card;
    }

    /// <summary>The school as the card's head names it: "Creature Enchantment", "War Magic".</summary>
    public static string SchoolTitle(MagicSchool school) => school switch
    {
        MagicSchool.War => "War Magic",
        MagicSchool.Life => "Life Magic",
        MagicSchool.Item => "Item Enchantment",
        MagicSchool.Creature => "Creature Enchantment",
        MagicSchool.Void => "Void Magic",
        _ => "",
    };
}
