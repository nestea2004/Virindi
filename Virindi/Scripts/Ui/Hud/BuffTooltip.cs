using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Combat;

namespace Virindi.Ui.Hud;

/// <summary>
/// The hover card for a buff bar icon, in AC++'s hover card look (layouts/windows/hover_card):
/// the spell's icon on its plate, the name bold 17 gold, the kind and school under it (green for
/// a buff, red for a debuff); a fading rule; the time left and level as value rows (the time red
/// when about to run out); a rule; the spell's text and any weaker spells it surpasses. Vitae
/// gets its own card. The tooltip popup itself wears the card's border and ground (<see cref="Style"/>).
/// Built fresh each time it is shown, so the time is current. Main thread only.
/// </summary>
public static class BuffTooltip
{
    public const int Width = (int)HoverCard.Inner;
    public static readonly Color DebuffText = new(1f, 0.38f, 0.32f);
    public static readonly Color BuffText = new(0.50f, 0.88f, 0.45f);
    public static readonly Color ItemText = new(0.86f, 0.70f, 0.40f);

    /// <summary>The style of the tooltip panel itself; put it on the owning control's theme as TooltipPanel's "panel".</summary>
    public static StyleBox Panel() => HoverCard.Box();

    /// <summary>Adds TooltipPanel and TooltipLabel styles to <paramref name="theme"/>.</summary>
    public static void Style(Theme theme)
    {
        theme.SetStylebox("panel", "TooltipPanel", Panel());
        theme.SetColor("font_color", "TooltipLabel", HoverCard.Ink);
        theme.SetFontSize("font_size", "TooltipLabel", 13);
    }

    /// <param name="remaining">Seconds left right now (infinite for item spells and vitae).</param>
    public static Control Build(BuffList.Buff buff, double remaining, bool debuff, SpellData? spells)
    {
        var spell = buff.Spell;
        var info = spells?.Spell(spell.SpellId);
        var box = HoverCard.Stack(Width);

        string name = info?.Name ?? (spell.IsVitae ? "Vitae" : $"Spell {spell.SpellId}");
        string kind = spell.IsVitae ? "Death penalty" : debuff ? "Debuff" : spell.IsItemSpell ? "Item spell" : "Buff";
        var kindColour = debuff || spell.IsVitae ? HoverCard.Red : spell.IsItemSpell ? HoverCard.Muted : HoverCard.Green;
        if (info is not null && !spell.IsVitae && SpellTooltip.SchoolTitle(info.School) is { Length: > 0 } school) kind += $"  -  {school}";
        box.AddChild(HoverCard.Head(spells?.Tile(spell.SpellId, 37), name, HoverCard.Gold, kind, kindColour));
        box.AddChild(HoverCard.Rule(fade: true, above: 9, below: 8));

        if (spell.IsVitae)
        {
            box.AddChild(HoverCard.Row("Penalty", $"-{spell.VitaePenaltyPercent}%", HoverCard.Red));
            box.AddChild(HoverCard.Rule(above: 10, below: 8));
            box.AddChild(HoverCard.Paragraph("To attributes, skills and vitals. Earn experience to work it off; dying again deepens it.", HoverCard.Ink));
            return box;
        }

        box.AddChild(HoverCard.Row("Time Left", BuffList.LongTime(remaining), BuffList.IsExpiring(remaining) ? HoverCard.Red : HoverCard.Ink));
        if (info is { Level: > 0 })
        {
            box.AddChild(HoverCard.Gap(HoverCard.RowGap));
            box.AddChild(HoverCard.Row("Level", AcClient.Core.World.Combat.SpellText.Roman(info.Level)));
        }

        bool text = info is not null && info.Description != "";
        if (text || buff.Surpassed.Count > 0)
        {
            box.AddChild(HoverCard.Rule(above: 10, below: 8));
            if (text) box.AddChild(HoverCard.Paragraph(info!.Description, HoverCard.Ink));
            if (buff.Surpassed.Count > 0)
            {
                var names = buff.Surpassed.Select(s => spells?.Spell(s.Spell.SpellId)?.Name ?? $"Spell {s.Spell.SpellId}");
                if (text) box.AddChild(HoverCard.Gap(3));
                box.AddChild(HoverCard.Paragraph("Surpasses: " + string.Join(", ", names), HoverCard.Muted, 14));
            }
        }
        return box;
    }

    /// <summary>The same card as plain text, for the icon's TooltipText (and screen readers).</summary>
    public static string PlainText(BuffList.Buff buff, double remaining, SpellInfo? info)
    {
        var spell = buff.Spell;
        var lines = new List<string> { info?.Name ?? (spell.IsVitae ? "Vitae" : $"Spell {spell.SpellId}") };
        if (spell.IsVitae)
        {
            lines.Add($"-{spell.VitaePenaltyPercent}% to attributes, skills and vitals until you earn back the experience lost to death.");
            return string.Join("\n", lines);
        }
        if (info is not null && info.Description != "") lines.Add(info.Description);
        lines.Add(BuffList.LongTime(remaining));
        if (buff.Surpassed.Count > 0)
            lines.Add("Surpasses: " + string.Join(", ", buff.Surpassed.Select(s => $"Spell {s.Spell.SpellId}")));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The card for a collapsed section's "+N" icon: one line per folded spell (icon, name, time
    /// left), then how to expand it again.
    /// </summary>
    /// <param name="remaining">Seconds left right now for a folded spell.</param>
    public static Control BuildFolded(IReadOnlyList<BuffList.Buff> folded, bool debuff, Func<BuffList.Buff, double> remaining, SpellData? spells)
    {
        var box = HoverCard.Stack(Width);
        box.AddChild(HoverCard.Line(FoldedTitle(folded.Count, debuff), HoverCard.Gold, 17, bold: true));
        box.AddChild(HoverCard.Rule(fade: true, above: 6, below: 8));
        bool first = true;
        foreach (var buff in folded)
        {
            var spell = buff.Spell;
            if (!first) box.AddChild(HoverCard.Gap(HoverCard.RowGap));
            first = false;
            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, HoverCard.RowHeight) };
            row.AddThemeConstantOverride("separation", 6);
            box.AddChild(row);
            row.AddChild(new TextureRect
            {
                Texture = spells?.Tile(spell.SpellId, 18),
                CustomMinimumSize = new Vector2(18, 18),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
            var colour = debuff ? HoverCard.Red : spell.IsItemSpell ? HoverCard.Muted : HoverCard.Ink;
            var name = HoverCard.Text(Name(spell, spells?.Spell(spell.SpellId)), 15, colour, box: HoverCard.RowHeight);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.CustomMinimumSize = new Vector2(60, HoverCard.RowHeight);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(name);
            double left = remaining(buff);
            string time = spell.IsVitae ? $"-{spell.VitaePenaltyPercent}%" : spell.IsItemSpell ? "item" : BuffList.ShortTime(left);
            row.AddChild(HoverCard.Text(time, 15, BuffList.IsExpiring(left) ? HoverCard.Red : HoverCard.Ink, bold: true, box: HoverCard.RowHeight));
        }
        box.AddChild(HoverCard.Rule(above: 10, below: 8));
        box.AddChild(HoverCard.Paragraph("Click to expand.", HoverCard.Muted, 14));
        return box;
    }

    /// <summary>The "+N" card as plain text.</summary>
    public static string PlainFolded(IReadOnlyList<BuffList.Buff> folded, bool debuff, SpellData? spells) =>
        string.Join("\n", folded.Select(b => Name(b.Spell, spells?.Spell(b.Spell.SpellId))).Prepend(FoldedTitle(folded.Count, debuff)));

    private static string FoldedTitle(int count, bool debuff) => $"{count} more {(debuff ? "debuff" : "buff")}{(count == 1 ? "" : "s")}";

    private static string Name(Enchantment spell, SpellInfo? info) => info?.Name ?? (spell.IsVitae ? "Vitae" : $"Spell {spell.SpellId}");
}
