using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// The spellbook: every learned spell with its icon, name, level and mana, filtered by school
/// and sorted by level or name. Double-click casts (<see cref="CastRequested"/>); dragging a row
/// carries <c>{"spell": id}</c>, which the action bar accepts. Drag the title bar to move it.
/// </summary>
public partial class SpellbookWindow : PanelContainer
{
    public const string DragKey = "spell";

    private static readonly MagicSchool?[] Filters = { null, MagicSchool.War, MagicSchool.Life, MagicSchool.Item, MagicSchool.Creature, MagicSchool.Void };

    private readonly SpellData? _data;
    private readonly VBoxContainer _rows = new();
    private readonly Label _count = new();
    private readonly Dictionary<MagicSchool?, Button> _filterButtons = new();
    private Button _byLevel = null!, _byName = null!;
    private IReadOnlyList<uint> _known = Array.Empty<uint>();
    private MagicSchool? _school;
    private int _level; // 0 = every level
    private readonly Dictionary<int, Button> _levelButtons = new();
    private bool _sortByName;
    private bool _dragging;

    public SpellbookWindow(SpellData? data)
    {
        _data = data;
        CustomMinimumSize = new Vector2(420, 520);
        AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 12, bottom: 12));

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 8);
        AddChild(stack);

        stack.AddChild(BuildTitleBar());
        stack.AddChild(BuildFilterRow());
        stack.AddChild(BuildLevelRow());
        stack.AddChild(BuildSortRow());

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        scroll.AddThemeStyleboxOverride("panel", AcuiArt.ListBox(4));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(_rows);
        stack.AddChild(scroll);
        UpdateButtons();
    }

    /// <summary>A spell row was double-clicked.</summary>
    public event Action<uint>? CastRequested;

    /// <summary>Shows these learned spells (ids not in the spell table are listed by number).</summary>
    public void SetSpells(IReadOnlyList<uint> known)
    {
        _known = known;
        Rebuild();
    }

    /// <summary>Shows only one school (null for all).</summary>
    public void SetSchool(MagicSchool? school)
    {
        _school = school;
        UpdateButtons();
        Rebuild();
    }

    /// <summary>Shows only spells of one level, 1 to 8 (0 for all).</summary>
    public void SetLevel(int level)
    {
        _level = level;
        UpdateButtons();
        Rebuild();
    }

    /// <summary>A spell level as the game writes it: I to VIII.</summary>
    public static string Roman(int level) => SpellText.Roman(level);

    public void SetSortByName(bool byName)
    {
        _sortByName = byName;
        UpdateButtons();
        Rebuild();
    }

    // ------------------------------------------------------------------ layout

    private Control _titleBar = null!, _close = null!;

    /// <summary>
    /// For a tab in another window (the character sheet): no frame, no close button, no dragging;
    /// it fills the space it is given.
    /// </summary>
    public void Embed()
    {
        _embedded = true;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        CustomMinimumSize = Vector2.Zero;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        _close.Visible = false;
        _titleBar.MouseFilter = MouseFilterEnum.Ignore;
    }

    private bool _embedded;

    private Control BuildTitleBar()
    {
        var bar = Palette.TitleRow("Spellbook", out var title);
        _titleBar = bar;
        bar.GuiInput += OnTitleInput;
        title.SizeFlagsHorizontal = SizeFlags.Fill;
        title.MouseFilter = MouseFilterEnum.Ignore;
        _count.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _count.AddThemeColorOverride("font_color", Palette.TextDim);
        _count.AddThemeFontSizeOverride("font_size", 13);
        _count.MouseFilter = MouseFilterEnum.Ignore;
        bar.AddChild(_count);
        var close = AcuiArt.CloseButton("Close (B)");
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        bar.AddChild(close);
        _close = close;
        return bar;
    }

    private Control BuildFilterRow()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 2);
        foreach (var school in Filters)
        {
            var button = new Button
            {
                Text = school is { } s ? SpellData.SchoolName(s) : "All",
                ToggleMode = true,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FocusMode = FocusModeEnum.None,
            };
            AcuiArt.StyleTab(button, 13, 6);
            if (school is { } tint) button.AddThemeColorOverride("font_color", SpellData.SchoolColour(tint));
            button.Pressed += () => SetSchool(school);
            _filterButtons[school ?? (MagicSchool)uint.MaxValue] = button;
            row.AddChild(button);
        }
        return row;
    }

    private Control BuildLevelRow()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        for (int level = 0; level <= 8; level++)
        {
            int l = level;
            var button = new Button
            {
                Text = level == 0 ? "All" : Roman(level),
                ToggleMode = true,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FocusMode = FocusModeEnum.None,
                TooltipText = level == 0 ? "Every level" : $"Level {Roman(level)} spells only",
            };
            AcuiArt.StyleChip(button, 13);
            button.Pressed += () => SetLevel(l);
            _levelButtons[level] = button;
            row.AddChild(button);
        }
        return row;
    }

    private Control BuildSortRow()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        var label = Screen.Caption("Sort by");
        label.AddThemeFontSizeOverride("font_size", 13);
        row.AddChild(label);
        _byLevel = new Button { Text = "Level", ToggleMode = true, FocusMode = FocusModeEnum.None };
        _byName = new Button { Text = "Name", ToggleMode = true, FocusMode = FocusModeEnum.None };
        _byLevel.Pressed += () => SetSortByName(false);
        _byName.Pressed += () => SetSortByName(true);
        foreach (var b in new[] { _byLevel, _byName }) { AcuiArt.StyleChip(b, 13); b.CustomMinimumSize = new Vector2(56, 0); row.AddChild(b); }
        var hint = new Label { Text = "double-click casts, drag to the bar", SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
        hint.AddThemeFontSizeOverride("font_size", 12);
        hint.AddThemeColorOverride("font_color", Palette.TextDim);
        row.AddChild(hint);
        return row;
    }

    private void UpdateButtons()
    {
        foreach (var (school, button) in _filterButtons)
            button.SetPressedNoSignal(school == (_school ?? (MagicSchool)uint.MaxValue));
        foreach (var (level, button) in _levelButtons) button.SetPressedNoSignal(level == _level);
        _byLevel?.SetPressedNoSignal(!_sortByName);
        _byName?.SetPressedNoSignal(_sortByName);
    }

    private void Rebuild()
    {
        foreach (var child in _rows.GetChildren()) child.QueueFree();

        var spells = _known
            .Select(id => _data?.Spell(id) ?? new SpellInfo(id, $"Spell {id}", "", MagicSchool.None, 0, 0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<uint>()))
            .Where(s => _school is null || s.School == _school)
            .Where(s => _level == 0 || s.Level == _level)
            .ToList();
        var sorted = _sortByName
            ? spells.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            : spells.OrderByDescending(s => s.Level).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var spell in sorted)
        {
            var row = new SpellRow(spell, _data?.IconTexture(spell.IconId));
            row.Activated += id => CastRequested?.Invoke(id);
            _rows.AddChild(row);
        }
        _count.Text = _school is null && _level == 0 ? $"{_known.Count} spells" : $"{spells.Count} of {_known.Count}";
    }

    private void OnTitleInput(InputEvent e)
    {
        if (_embedded) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } button) _dragging = button.Pressed;
        else if (e is InputEventMouseMotion motion && _dragging) Position += motion.Relative;
    }
}

/// <summary>One spellbook line: icon, name (school-tinted), level, mana. Drag source and double-click target; hover shows the spell's card.</summary>
public partial class SpellRow : PanelContainer
{
    private static readonly StyleBox Normal = new StyleBoxEmpty { ContentMarginLeft = 3, ContentMarginRight = 3, ContentMarginTop = 3, ContentMarginBottom = 3 };
    private static readonly StyleBox Hover = AcuiArt.Row("hover", 3, 3);

    private readonly SpellInfo _spell;
    private readonly Texture2D? _icon;

    public SpellRow(SpellInfo spell, Texture2D? icon)
    {
        _spell = spell;
        _icon = icon;
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = spell.Description == "" ? spell.Name : $"{spell.Name}\n{spell.Description}";
        AddThemeStyleboxOverride("panel", Normal);
        MouseEntered += () => AddThemeStyleboxOverride("panel", Hover);
        MouseExited += () => AddThemeStyleboxOverride("panel", Normal);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        AddChild(row);

        row.AddChild(new TextureRect
        {
            Texture = icon,
            CustomMinimumSize = new Vector2(32, 32),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        row.AddChild(Cell(spell.Name, 0, SpellData.SchoolColour(spell.School), expand: true));
        row.AddChild(Cell(SpellbookWindow.Roman(spell.Level), 40, Palette.Text));
        row.AddChild(Cell(spell.BaseMana > 0 ? $"{spell.BaseMana} mana" : "", 74, Palette.Mana.Lightened(0.45f)));
    }

    /// <summary>Double-clicked: the spell id.</summary>
    public event Action<uint>? Activated;

    public override GodotObject _MakeCustomTooltip(string forText) =>
        SpellTooltip.Build(_spell, _icon, footer: "Double-click to cast · drag to the action bar");

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true })
        {
            Activated?.Invoke(_spell.Id);
            AcceptEvent();
        }
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        var preview = new TextureRect { Texture = _icon, Size = new Vector2(32, 32), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        SetDragPreview(preview);
        return new Godot.Collections.Dictionary { [SpellbookWindow.DragKey] = _spell.Id };
    }

    private static Label Cell(string text, int width, Color colour, bool expand = false)
    {
        var label = new Label
        {
            Text = text,
            CustomMinimumSize = new Vector2(width, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = expand ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        if (expand) label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.AddThemeFontSizeOverride("font_size", 14);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }
}
