using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Combat;

namespace Virindi.Ui.Hud;

/// <summary>
/// The hover card for a buff bar icon: icon, name and kind on top, school and level, the spell's
/// description, time left (red when about to run out) and any weaker spells it surpasses. Vitae
/// gets its own card. Built fresh each time it is shown, so the time is current. Type as AC++'s
/// effects window (ACUI layout <c>effects/selected</c>): the spell's name in bold 15 gold, its
/// description in 15 #F9F9F3; the "+N" card lists the folded spells as the window's rows do, the
/// name in 15 and the time left at the right in the muted colour ("35 min", "&lt;1 min", "1h 12m").
/// Main thread only.
/// </summary>
public static class BuffTooltip
{
    public const int Width = 300;
    public static readonly Color DebuffText = new(1f, 0.38f, 0.32f);
    public static readonly Color BuffText = new(0.50f, 0.88f, 0.45f);
    public static readonly Color ItemText = new(0.86f, 0.70f, 0.40f);

    /// <summary>The style of the tooltip panel itself; put it on the owning control's theme as TooltipPanel's "panel".</summary>
    public static StyleBox Panel() => AcuiArt.TooltipCard();

    /// <summary>Adds TooltipPanel and TooltipLabel styles to <paramref name="theme"/>.</summary>
    public static void Style(Theme theme)
    {
        theme.SetStylebox("panel", "TooltipPanel", Panel());
        theme.SetColor("font_color", "TooltipLabel", Palette.Text);
        theme.SetFontSize("font_size", "TooltipLabel", 13);
    }

    /// <param name="remaining">Seconds left right now (infinite for item spells and vitae).</param>
    public static Control Build(BuffList.Buff buff, double remaining, bool debuff, SpellData? spells)
    {
        var spell = buff.Spell;
        var info = spells?.Spell(spell.SpellId);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(Width, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 4);

        // Header: icon, name, kind.
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 8);
        box.AddChild(head);
        var icon = new TextureRect
        {
            Texture = spells?.Tile(spell.SpellId, 36),
            CustomMinimumSize = new Vector2(36, 36),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
        };
        head.AddChild(icon);
        var titles = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        titles.AddThemeConstantOverride("separation", 0);
        head.AddChild(titles);
        string name = info?.Name ?? (spell.IsVitae ? "Vitae" : $"Spell {spell.SpellId}");
        titles.AddChild(Line(name, HudArt.Gold, 15, wrap: Width - 44, bold: true));
        string kind = spell.IsVitae ? "Death penalty" : debuff ? "Debuff" : spell.IsItemSpell ? "Item spell" : "Buff";
        var kindColour = debuff ? DebuffText : spell.IsItemSpell ? ItemText : BuffText;
        if (info is not null && !spell.IsVitae)
            kind += $"  -  {SpellData.SchoolName(info.School)}{(info.Level > 0 ? $", level {info.Level}" : "")}";
        titles.AddChild(Line(kind, kindColour, 13));

        if (spell.IsVitae)
        {
            box.AddChild(Line($"-{spell.VitaePenaltyPercent}% to attributes, skills and vitals", DebuffText, 13));
            box.AddChild(Line("Earn experience to work it off; dying again deepens it.", Palette.TextDim, 12, wrap: Width));
            return box;
        }

        if (info is not null && info.Description != "")
            box.AddChild(Line(info.Description, WindowArt.Ink, 15, wrap: Width));

        box.AddChild(Line(BuffList.LongTime(remaining), BuffList.IsExpiring(remaining) ? DebuffText : HudArt.InkMuted, 15));

        if (buff.Surpassed.Count > 0)
        {
            var names = buff.Surpassed.Select(s => spells?.Spell(s.Spell.SpellId)?.Name ?? $"Spell {s.Spell.SpellId}");
            box.AddChild(Line("Surpasses: " + string.Join(", ", names), Palette.TextDim, 12, wrap: Width));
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
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(Width, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 3);
        box.AddChild(Line(FoldedTitle(folded.Count, debuff), HudArt.Gold, 15, bold: true));
        foreach (var buff in folded)
        {
            var spell = buff.Spell;
            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 6);
            box.AddChild(row);
            row.AddChild(new TextureRect
            {
                Texture = spells?.Tile(spell.SpellId, 18),
                CustomMinimumSize = new Vector2(18, 18),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
            var colour = debuff ? DebuffText : spell.IsItemSpell ? ItemText : WindowArt.Ink;
            var name = Line(Name(spell, spells?.Spell(spell.SpellId)), colour, 15);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.CustomMinimumSize = new Vector2(60, 0);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(name);
            double left = remaining(buff);
            string time = spell.IsVitae ? $"-{spell.VitaePenaltyPercent}%" : spell.IsItemSpell ? "" : EffectsTime(left);
            row.AddChild(Line(time, BuffList.IsExpiring(left) ? DebuffText : HudArt.InkMuted, 15));
        }
        box.AddChild(Line("Click to expand.", Palette.TextDim, 11));
        return box;
    }

    /// <summary>The "+N" card as plain text.</summary>
    public static string PlainFolded(IReadOnlyList<BuffList.Buff> folded, bool debuff, SpellData? spells) =>
        string.Join("\n", folded.Select(b => Name(b.Spell, spells?.Spell(b.Spell.SpellId))).Prepend(FoldedTitle(folded.Count, debuff)));

    private static string FoldedTitle(int count, bool debuff) => $"{count} more {(debuff ? "debuff" : "buff")}{(count == 1 ? "" : "s")}";

    private static string Name(Enchantment spell, SpellInfo? info) => info?.Name ?? (spell.IsVitae ? "Vitae" : $"Spell {spell.SpellId}");

    /// <summary>
    /// Time left as AC++'s effects window writes it: whole minutes ("59 min"), "&lt;1 min" in the
    /// last minute, "1h 12m" from an hour; nothing for a spell with no end.
    /// </summary>
    public static string EffectsTime(double seconds)
    {
        if (double.IsInfinity(seconds) || double.IsNaN(seconds) || seconds < 0) return "";
        if (seconds < 60) return "<1 min";
        int minutes = (int)(seconds / 60);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60}h {minutes % 60}m";
    }

    private static Label Line(string text, Color colour, int size, int wrap = 0, bool bold = false)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", bold ? Palette.SerifBold : Palette.Serif);
        if (wrap > 0)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(wrap, 0);
        }
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeConstantOverride("outline_size", 0);
        return label;
    }
}
