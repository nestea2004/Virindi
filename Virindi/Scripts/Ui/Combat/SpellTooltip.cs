using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// The rich hover card for a spell, WoW-style: icon and name in the school's colour, the level
/// as a Roman numeral with the school, mana cost and what it is cast on, the description, and
/// an optional status line (low mana, not known) and key hint. Built fresh for each hover from
/// <c>_MakeCustomTooltip</c>; Godot puts it in the themed tooltip popup.
/// </summary>
public static class SpellTooltip
{
    private const float Width = 300;

    /// <summary>The card for <paramref name="spell"/>; <paramref name="keyHint"/> and <paramref name="usability"/> add the footer lines.</summary>
    public static Control Build(SpellInfo spell, Texture2D? icon, string keyHint = "", SpellUsability usability = SpellUsability.Ready, string footer = "")
    {
        var tint = SpellData.SchoolColour(spell.School);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(Width, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        card.AddThemeStyleboxOverride("panel", AcuiArt.TooltipCard(tint.Darkened(0.2f)));
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 3);
        card.AddChild(stack);

        // Header: icon, name, and "Level VII Creature" under it.
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        stack.AddChild(header);
        if (icon is not null)
            header.AddChild(new TextureRect
            {
                Texture = icon,
                CustomMinimumSize = new Vector2(32, 32),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            });
        var titles = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        titles.AddThemeConstantOverride("separation", 0);
        header.AddChild(titles);
        titles.AddChild(Line(spell.Name, tint, 16, wrap: true));
        string level = spell.Level > 0 ? $"Level {SpellText.Roman(spell.Level)} " : "";
        string kind = SpellText.Kind(spell);
        titles.AddChild(Line($"{level}{SpellData.SchoolName(spell.School)} Magic{(kind == "" ? "" : "  ·  " + kind)}", Palette.Text, 13));

        // Facts: cost on the left, target on the right, like a WoW cost / range row.
        var facts = new HBoxContainer();
        stack.AddChild(facts);
        var mana = Line(spell.BaseMana > 0 ? $"{spell.BaseMana} Mana" : "No mana cost", Palette.Mana.Lightened(0.45f), 13);
        mana.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        facts.AddChild(mana);
        var target = Line(SpellText.Targets(spell), Palette.Text, 13);
        target.HorizontalAlignment = HorizontalAlignment.Right;
        facts.AddChild(target);

        if (spell.Description != "") stack.AddChild(Line(spell.Description, Palette.Gold, 13, wrap: true));

        switch (usability)
        {
            case SpellUsability.LowMana:
                stack.AddChild(Line("Not enough mana (Mana Conversion may lower the cost)", new Color(0.55f, 0.65f, 1f), 12, wrap: true));
                break;
            case SpellUsability.NotKnown:
                stack.AddChild(Line("You do not know this spell", new Color(1f, 0.35f, 0.3f), 12));
                break;
        }
        if (footer != "") stack.AddChild(Line(footer, Palette.TextDim, 12, wrap: true));
        if (keyHint != "") stack.AddChild(Line($"Key: {keyHint}", Palette.TextDim, 12));
        return card;
    }

    private static Label Line(string text, Color colour, int size, bool wrap = false)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        if (wrap)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(Width - 60, 0);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 3);
        return label;
    }
}
