using AcClient.Core.World.Appraisal;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inspect;

/// <summary>
/// The full look at an item, as a card: icon, name and what it is across the top; the physical
/// side on the left (armour level and protections, or weapon damage and defences, ratings,
/// properties, tags) and the magic side on the right (spells with icons, mana, enchantments on it);
/// requirements, description, value and burden across the bottom. A side with nothing on it is
/// left out. Drag it anywhere; it refreshes when a newer appraisal arrives.
/// </summary>
public partial class ItemInspectWindow : PanelContainer
{
    private static readonly Color Good = new(0.45f, 0.86f, 0.45f);
    private static readonly Color Bad = new(0.92f, 0.42f, 0.38f);
    private static readonly Color SpellColour = new(0.56f, 0.74f, 1f);
    private static readonly Color Rule = new(0.56f, 0.44f, 0.26f, 0.45f);
    private const int ColumnWidth = 300;

    private readonly TextureRect _icon;
    private readonly Label _name, _subtitle;
    private readonly HBoxContainer _columns;
    private readonly VBoxContainer _left, _right, _bottom;
    private readonly Control _divider;
    private bool _dragging;

    /// <summary>Whether you may inscribe the item shown.</summary>
    public Func<ItemAppraisal, bool>? MayInscribe { get; set; }
    /// <summary>Writes an inscription on an item (empty removes it).</summary>
    public Action<uint, string>? Inscribe { get; set; }
    private bool _inscribing;

    /// <summary>The object shown (its guid), or 0.</summary>
    public uint Shown { get; private set; }

    public ItemInspectWindow()
    {
        WindowPlaces.Keep(this);
        Theme = Palette.CreateTheme();
        MouseFilter = MouseFilterEnum.Stop;
        // ACUI's framed window; its title bar is as tall as this window's header (icon, name, what it is).
        var window = AcuiArt.Window(titleHeight: 58, side: 14, bottom: 14);
        window.ContentMarginTop = 10;
        AddThemeStyleboxOverride("panel", window);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);

        // Header (also the drag handle): icon, name, what it is, close.
        var header = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Move };
        header.AddThemeConstantOverride("separation", 10);
        header.GuiInput += OnDragInput;
        root.AddChild(header);
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(46, 46), MouseFilter = MouseFilterEnum.Pass };
        frame.AddThemeStyleboxOverride("panel", Palette.Box(new Color(0.02f, 0.02f, 0.03f), Palette.PanelEdgeBright, border: 1, radius: 3, margin: 2));
        _icon = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Pass };
        frame.AddChild(_icon);
        header.AddChild(frame);
        var names = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Pass };
        names.AddThemeConstantOverride("separation", 1);
        header.AddChild(names);
        _name = Text("", 18, Palette.Gold);
        Palette.StyleTitle(_name, 18);
        names.AddChild(_name);
        _subtitle = Text("", 12, Palette.TextDim);
        names.AddChild(_subtitle);
        var close = AcuiArt.CloseButton();
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        header.AddChild(close);


        _columns = new HBoxContainer();
        _columns.AddThemeConstantOverride("separation", 16);
        root.AddChild(_columns);
        _left = Column();
        _columns.AddChild(_left);
        _divider = new ColorRect { Color = Rule, CustomMinimumSize = new Vector2(1, 0) };
        _columns.AddChild(_divider);
        _right = Column();
        _columns.AddChild(_right);

        _bottom = new VBoxContainer();
        _bottom.AddThemeConstantOverride("separation", 10);
        root.AddChild(_bottom);
    }

    /// <summary>Shows an appraisal. <paramref name="spellName"/> and <paramref name="spellIcon"/> look spells up by id.</summary>
    public void Show(ItemAppraisal a, string name, Texture2D? icon, Func<uint, string?> spellName, Func<uint, Texture2D?>? spellIcon = null)
    {
        // A fresh appraisal of the same item mustn't wipe out what is being written on it.
        if (_inscribing && Visible && Shown == a.Guid) return;
        _inscribing = false;
        Shown = a.Guid;
        _icon.Texture = icon;
        _name.Text = name;
        string subtitle = AppraisalSheet.Coverage(a) ?? AppraisalSheet.Subtitle(a);
        _subtitle.Text = a.Success ? subtitle : subtitle + "  ·  appraisal failed, details hidden";

        Clear(_left);
        Clear(_right);
        Clear(_bottom);
        BuildPhysical(a);
        BuildMagic(a, spellName, spellIcon);
        BuildBottom(a);

        bool left = _left.GetChildCount() > 0, right = _right.GetChildCount() > 0;
        _left.Visible = left;
        _right.Visible = right;
        _divider.Visible = left && right;
        _columns.Visible = left || right;

        Visible = true;
        ResetSize();
        Callable.From(ResetSize).CallDeferred(); // again once wrapped text has its height
    }

    // ------------------------------------------------------------------ physical side

    private void BuildPhysical(ItemAppraisal a)
    {
        var w = a.Weapon;
        var type = (AcClient.Core.World.ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);

        // Armour: the level, big, and how it holds against each damage type.
        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0)
        {
            var section = Section(_left);
            section.AddChild(BigRow("Armor Level", al.ToString(), a.ArmorHighlight != 0 ? Good : Good));
            var protections = AppraisalSheet.Protections(a);
            if (protections.Count > 0)
            {
                var grid = new GridContainer { Columns = 2 };
                grid.AddThemeConstantOverride("h_separation", 14);
                grid.AddThemeConstantOverride("v_separation", 3);
                foreach (var p in protections) grid.AddChild(ProtectionCell(p));
                section.AddChild(grid);
            }
        }

        // Weapons: damage up top, then speed and bonuses.
        if (AppraisalSheet.CasterBonus(a) is { } caster)
        {
            var section = Section(_left, $"{caster.Element} Spell Damage");
            var tiles = Tiles(section);
            tiles.AddChild(Tile($"+{caster.VsMonsters * 100:0.#}%", "vs. Monsters", wide: true));
            tiles.AddChild(Tile($"+{caster.VsPlayers * 100:0.#}%", "vs. Players", wide: true));
        }
        else if (w is not null && type.HasFlag(AcClient.Core.World.ItemType.MeleeWeapon) && w.Damage > 0)
        {
            var section = Section(_left);
            string element = AppraisalSheet.ElementName(w.DamageType);
            section.AddChild(BigRow($"{(element == "Elemental" ? "" : element + " ")}Damage", $"{w.Damage * (1 - w.Variance):0.#} – {w.Damage}", Palette.Text));
        }
        else if (w is not null && type.HasFlag(AcClient.Core.World.ItemType.MissileWeapon))
        {
            var section = Section(_left, "Damage");
            var tiles = Tiles(section);
            if (w.DamageMod > 1) tiles.AddChild(Tile($"+{(w.DamageMod - 1) * 100:0}%", "Damage Bonus", wide: true));
            if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and > 0) tiles.AddChild(Tile($"+{elemental}", "Elemental", wide: true));
        }

        // Aetheria, cloaks and other things that earn XP while worn.
        if (ItemLevel.Of(a) is { } level)
        {
            var section = Section(_left);
            section.AddChild(BigRow("Item Level", $"{level.Level} / {level.Max}", Good));
            section.AddChild(Row("Item XP", $"{level.Xp:N0} / {level.Next:N0}", Palette.TextDim, Palette.Text));
            section.AddChild(Bar(level.Progress, new Color(0.62f, 0.40f, 0.86f)));
            section.AddChild(Text(level.IsMax ? "Maximum level" : $"{level.ToGo:N0} XP to level {level.Level + 1}", 11, Palette.TextDim));
        }

        var stats = new List<(string, string)>();
        if (w is { Speed: > 0 }) stats.Add(("Speed", $"{w.Speed}"));
        if (w is { Offense: > 1 }) stats.Add(("Attack", $"+{(w.Offense - 1) * 100:0.#}%"));
        if (a.Float(Prop.Float.WeaponDefense) is double md and > 1) stats.Add(("Melee Defense", $"+{(md - 1) * 100:0.#}%"));
        if (a.Float(Prop.Float.WeaponMissileDefense) is double mi and > 1) stats.Add(("Missile Defense", $"+{(mi - 1) * 100:0.#}%"));
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mg and > 1) stats.Add(("Magic Defense", $"+{(mg - 1) * 100:0.#}%"));
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and > 0) stats.Add(("Mana Conversion", $"+{mc * 100:0}%"));
        if (stats.Count > 0)
        {
            var section = Section(_left);
            foreach (var (label, value) in stats) section.AddChild(Row(label, value, Palette.TextDim, Good));
        }

        // Ratings as tiles, vitality under them.
        var ratings = AppraisalSheet.Ratings(a);
        int vitality = a.Int(Prop.Int.GearMaxHealth) ?? 0;
        if (ratings.Count > 0 || vitality > 0)
        {
            var section = Section(_left, "Ratings");
            if (ratings.Count > 0)
            {
                var tiles = Tiles(section);
                foreach (var (label, value) in ratings) tiles.AddChild(Tile(value.ToString(), label));
            }
            if (vitality > 0) section.AddChild(Row("Vitality", $"+{vitality}", Palette.TextDim, Good));
        }

        var properties = AppraisalSheet.Properties(a);
        if (properties.Count > 0)
        {
            var section = Section(_left, "Properties");
            foreach (var (label, value) in properties) section.AddChild(Row(label, value, Palette.Text, Palette.Text));
        }

        var tags = AppraisalSheet.Tags(a);
        if (tags.Count > 0)
        {
            var section = Section(_left);
            var flow = new HFlowContainer();
            flow.AddThemeConstantOverride("h_separation", 6);
            flow.AddThemeConstantOverride("v_separation", 6);
            foreach (var tag in tags) flow.AddChild(Chip(tag));
            section.AddChild(flow);
        }
    }

    // ------------------------------------------------------------------ magic side

    private void BuildMagic(ItemAppraisal a, Func<uint, string?> spellName, Func<uint, Texture2D?>? spellIcon)
    {
        var spells = AppraisalSheet.Spells(a, spellName);
        int maxMana = a.Int(Prop.Int.ItemMaxMana) ?? 0;
        if (spells.Count > 0 || maxMana > 0)
        {
            string craft = a.Int(Prop.Int.ItemSpellcraft) is int sc and > 0 ? $"Spellcraft {sc}" : "";
            var section = Section(_right, "Spells", craft);
            foreach (var spell in spells) section.AddChild(SpellLine(spell, spellIcon?.Invoke(spell.Id)));
            if (maxMana > 0)
            {
                int mana = a.Int(Prop.Int.ItemCurMana) ?? 0;
                section.AddChild(Row("Mana", $"{mana:N0} / {maxMana:N0}", Palette.TextDim, Palette.Text));
                section.AddChild(Bar(mana / (float)maxMana, new Color(0.30f, 0.52f, 0.95f)));
                if (AppraisalSheet.ManaCost(a) is { } cost) section.AddChild(Text(cost, 11, Palette.TextDim));
            }
        }

        var (count, summary) = AppraisalSheet.Enchantments(a, spellName);
        if (count > 0)
        {
            var section = Section(_right, "Enchantments", $"{count} active");
            var text = Text(summary, 13, Good);
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.CustomMinimumSize = new Vector2(ColumnWidth, 0);
            section.AddChild(text);
        }
    }

    // ------------------------------------------------------------------ across the bottom

    private void BuildBottom(ItemAppraisal a)
    {
        var requirements = AppraisalSheet.Requirements(a);
        if (requirements.Count > 0)
        {
            _bottom.AddChild(Line());
            var section = new VBoxContainer();
            section.AddThemeConstantOverride("separation", 3);
            section.AddChild(Heading("Requires", ""));
            foreach (var r in requirements) section.AddChild(Row(r.Text, r.Value, Palette.Text, Good));
            _bottom.AddChild(section);
        }

        var notes = AppraisalText.Notes(a).Where(n => !n.StartsWith("Made by")).ToList();
        if (notes.Count > 0)
        {
            _bottom.AddChild(Line());
            foreach (var note in notes)
            {
                var label = Text(note, 12, Palette.TextDim);
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                label.CustomMinimumSize = new Vector2(Math.Max(ColumnWidth, _columns.GetCombinedMinimumSize().X), 0);
                _bottom.AddChild(label);
            }
        }

        if (MayInscribe?.Invoke(a) == true) _bottom.AddChild(InscribeBox(a));

        _bottom.AddChild(Line());
        var footer = new HBoxContainer();
        if (a.Int(Prop.Int.Value) is int value) footer.AddChild(Pair("Value", value.ToString("N0")));
        footer.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (a.Int(Prop.Int.EncumbranceVal) is int burden) footer.AddChild(Pair("Burden", burden.ToString("N0")));
        _bottom.AddChild(footer);
    }

    /// <summary>The Inscribe button, which opens into a box to write in, with Save and Cancel.</summary>
    private Control InscribeBox(ItemAppraisal a)
    {
        string current = a.String(Prop.Str.Inscription) ?? "";
        var box = new VBoxContainer { Theme = Virindi.Ui.Options.MenuKit.Theme };
        box.AddThemeConstantOverride("separation", 6);
        var open = Virindi.Ui.Options.MenuKit.Button(current == "" ? "Inscribe" : "Change inscription");
        open.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        box.AddChild(open);
        open.Pressed += () =>
        {
            _inscribing = true;
            open.Visible = false;
            var text = new NoteEditor
            {
                Text = current, MaxCharacters = Inscribing.MaxLength, CustomMinimumSize = new Vector2(ColumnWidth, 76),
                PlaceholderText = current == "" ? "What should it say?" : "Leave it empty to remove the inscription.",
            };
            box.AddChild(text);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            row.AddChild(Virindi.Ui.Options.MenuKit.Button("Save", () => Done(text.Text)));
            row.AddChild(Virindi.Ui.Options.MenuKit.Button("Cancel", () => Done(null)));
            box.AddChild(row);
            text.Writing = true;

            void Done(string? words)
            {
                _inscribing = false;
                text.Visible = row.Visible = false;
                text.QueueFree();
                row.QueueFree();
                open.Visible = true;
                Callable.From(ResetSize).CallDeferred();
                if (words is not null && Inscribing.Clean(words) != current) Inscribe?.Invoke(a.Guid, words);
            }
        };
        if (OS.GetCmdlineUserArgs().Contains("--inscribe")) Callable.From(() => open.EmitSignal(BaseButton.SignalName.Pressed)).CallDeferred(); // the preview
        return box;
    }

    // ------------------------------------------------------------------ pieces

    private static VBoxContainer Column()
    {
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(ColumnWidth, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 10);
        return column;
    }

    /// <summary>A section of a column, ruled off from the one above, with an optional gold heading.</summary>
    private static VBoxContainer Section(VBoxContainer column, string heading = "", string note = "")
    {
        if (column.GetChildCount() > 0) column.AddChild(Line());
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 3);
        if (heading != "") section.AddChild(Heading(heading, note));
        column.AddChild(section);
        return section;
    }

    private static Control Heading(string text, string note)
    {
        var row = new HBoxContainer();
        var label = Text(text, 13, Palette.Gold);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(label);
        if (note != "") row.AddChild(Text(note, 12, Palette.TextDim));
        return row;
    }

    private static Control Row(string label, string value, Color labelColour, Color valueColour)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var l = Text(label, 13, labelColour);
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(l);
        row.AddChild(Text(value, 13, valueColour));
        return row;
    }

    /// <summary>A thin bar filled to <paramref name="share"/> (0 to 1).</summary>
    private static Control Bar(float share, Color colour)
    {
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, Value = share, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 5) };
        bar.AddThemeStyleboxOverride("background", Palette.Box(new Color(1, 1, 1, 0.08f), new Color(0, 0, 0, 0), border: 0, radius: 2, margin: 0));
        bar.AddThemeStyleboxOverride("fill", Palette.Box(colour, new Color(0, 0, 0, 0), border: 0, radius: 2, margin: 0));
        return bar;
    }

    private static Control BigRow(string label, string value, Color valueColour)
    {
        var row = new HBoxContainer();
        var l = Text(label, 14, Palette.TextDim);
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(l);
        row.AddChild(Text(value, 22, valueColour));
        return row;
    }

    private static Control ProtectionCell(Protection p)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(142, 0) };
        row.AddThemeConstantOverride("separation", 6);
        row.TooltipText = $"{p.Element}: {p.Word} ({p.Mod:0.##}x)";
        row.MouseFilter = MouseFilterEnum.Pass;
        var dot = new Panel { CustomMinimumSize = new Vector2(10, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        dot.AddThemeStyleboxOverride("panel", Palette.Box(ElementColour(p.Element), new Color(0, 0, 0, 0.6f), border: 1, radius: 5, margin: 0));
        row.AddChild(dot);
        Color word = p.Mod >= 1.2f ? Good : p.Mod < 0.8f ? Bad : Palette.Text;
        var name = Text(p.Word, 12, word);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(name);
        row.AddChild(Text(p.Value.ToString(), 12, word == Bad ? Bad : Palette.Text));
        return row;
    }

    private static Color ElementColour(string element) => element switch
    {
        "Slash" => new Color(0.78f, 0.78f, 0.82f), "Pierce" => new Color(0.60f, 0.70f, 0.85f), "Bludgeon" => new Color(0.70f, 0.58f, 0.42f),
        "Fire" => new Color(0.95f, 0.45f, 0.15f), "Cold" => new Color(0.45f, 0.80f, 1f), "Acid" => new Color(0.45f, 0.85f, 0.30f),
        "Lightning" => new Color(0.95f, 0.85f, 0.30f), "Nether" => new Color(0.60f, 0.35f, 0.85f), _ => Palette.TextDim,
    };

    private static HBoxContainer Tiles(VBoxContainer section)
    {
        var tiles = new HBoxContainer();
        tiles.AddThemeConstantOverride("separation", 5);
        section.AddChild(tiles);
        return tiles;
    }

    private static Control Tile(string value, string label, bool wide = false)
    {
        var tile = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(wide ? 120 : 64, 0) };
        tile.AddThemeStyleboxOverride("panel", Palette.Box(new Color(1, 1, 1, 0.04f), new Color(1, 1, 1, 0.12f), border: 1, radius: 3, margin: 4));
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 0);
        tile.AddChild(stack);
        var v = Text(value, wide ? 17 : 15, Palette.Text);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        stack.AddChild(v);
        var l = Text(label, 10, Palette.TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        stack.AddChild(l);
        return tile;
    }

    private static Control Chip(string text)
    {
        var chip = new PanelContainer();
        chip.AddThemeStyleboxOverride("panel", Palette.Box(new Color(0.20f, 0.15f, 0.08f, 0.8f), Palette.PanelEdge, border: 1, radius: 3, margin: 4));
        chip.AddChild(Text(text, 12, Palette.Text));
        return chip;
    }

    private static Control SpellLine(SheetSpell spell, Texture2D? icon)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass, TooltipText = spell.Name };
        row.AddThemeConstantOverride("separation", 6);
        var image = new TextureRect
        {
            Texture = icon, CustomMinimumSize = new Vector2(18, 18), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(image);
        // Long names give up a little to stay on one line; the tooltip has the full one.
        string name = spell.Name.Length > 30 ? AppraisalText.ShortSpellName(spell.Name) : spell.Name;
        var label = Text(name, 13, spell.Cantrip ? Palette.Gold : SpellColour);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.ClipText = true;
        row.AddChild(label);
        if (spell.Role != "") row.AddChild(Text(spell.Role, 11, Palette.TextDim));
        return row;
    }

    private static Control Pair(string label, string value)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(Text(label, 13, Palette.TextDim));
        row.AddChild(Text(value, 13, Palette.Text));
        return row;
    }

    /// <summary>ACUI's hairline between sections.</summary>
    private static Control Line()
    {
        var line = new Panel { CustomMinimumSize = new Vector2(0, 2), MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeStyleboxOverride("panel", AcuiArt.Nine("hairline", 0));
        line.Modulate = new Color(1, 1, 1, 0.6f);
        return line;
    }

    private static Label Text(string text, int size, Color colour)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); }
    }

    private void OnDragInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _dragging = b.Pressed;
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            var parent = GetParentAreaSize();
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
        }
    }
}
