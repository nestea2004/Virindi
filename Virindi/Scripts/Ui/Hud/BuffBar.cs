using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Combat;

namespace Virindi.Ui.Hud;

/// <summary>
/// WoW-style auras in the top-right corner, left of the minimap: buffs in rows that fill from the
/// right, debuffs in their own rows underneath with a red border. Each icon shows its time left
/// underneath (or, with compact timers, small on the icon itself), blinks in its last fifteen
/// seconds, and explains itself on hover with a <see cref="BuffTooltip"/> card. One icon per spell
/// category: the strongest of a kind is shown, and the card names any weaker ones it surpasses.
/// <para>
/// Buffs and debuffs are separate <see cref="Section"/>s, each with its own icon size, icons per
/// row, timer style and collapsed state, following <see cref="GameSettings"/> unless set here.
/// Condensing is done in place: the mouse wheel over a section's icons resizes them, Ctrl+wheel
/// changes how many fit in a row, and the arrow tab at the section's right end (or a click on its
/// "+N" icon) collapses it to one row with item spells and the overflow folded into "+N".
/// Changes made that way are saved shortly after. Only the icons and tabs take the mouse; the
/// gaps between them leave it to the world. Main thread only; it polls the registry, which the
/// network thread writes.
/// </para>
/// </summary>
public partial class BuffBar : Control
{
    /// <summary>The default icon size; the live ones are each <see cref="Section.IconSize"/>.</summary>
    public const int DefaultIconSize = 32;
    private const int Gap = 4;
    private const int RowGap = 8;
    private const int TabWidth = 11;
    private const int SizeStep = 2;
    private const double SaveDelay = 1.5;
    private static readonly Color DebuffEdge = new(0.85f, 0.12f, 0.10f);
    private static readonly Color BuffEdge = new(0.05f, 0.05f, 0.05f);
    private static readonly Color ItemEdge = new(0.55f, 0.44f, 0.20f);

    private static readonly HashSet<string> Watched = new()
    {
        nameof(GameSettings.BuffIconSize), nameof(GameSettings.DebuffIconSize), nameof(GameSettings.BuffsPerRow),
        nameof(GameSettings.DebuffsPerRow), nameof(GameSettings.BuffCompactTimers), nameof(GameSettings.DebuffCompactTimers),
        nameof(GameSettings.BuffsCollapsed), nameof(GameSettings.DebuffsCollapsed), nameof(GameSettings.ShowItemSpells), "*",
    };

    private readonly Func<IReadOnlyList<ActiveEnchantment>> _source;
    private readonly Func<int> _version;
    private readonly List<Aura> _auras = new();
    private readonly List<Control> _tabs = new();
    private int _shown = -1;
    private double _sinceTick;
    private double _saveIn;
    private bool? _showItemSpells;

    public BuffBar(Func<IReadOnlyList<ActiveEnchantment>> source, Func<int> version)
    {
        _source = source;
        _version = version;
        Buffs = new Section(this, debuff: false);
        Debuffs = new Section(this, debuff: true);
        MouseFilter = MouseFilterEnum.Ignore;
        var theme = Palette.CreateTheme();
        BuffTooltip.Style(theme);
        Theme = theme;
    }

    public BuffBar(EnchantmentRegistry registry) : this(registry.Snapshot, () => registry.Version) { }

    /// <summary>Spell names, descriptions and icons; without it the icons are plain squares.</summary>
    public SpellData? Spells { get; set; }

    /// <summary>The buff rows' layout.</summary>
    public Section Buffs { get; }

    /// <summary>The debuff rows' layout.</summary>
    public Section Debuffs { get; }

    /// <summary>The buff icon size in pixels; setting it overrides both sections' size.</summary>
    public int IconSize
    {
        get => Buffs.IconSize;
        set { Buffs.IconSize = value; Debuffs.IconSize = value; }
    }

    /// <summary>When false, spells from worn items (no timer) are left out; set it to override <see cref="GameSettings.ShowItemSpells"/>. Vitae always shows.</summary>
    public bool ShowItemSpells
    {
        get => _showItemSpells ?? GameSettings.Current.ShowItemSpells;
        set { _showItemSpells = value; _shown = -1; }
    }

    private static int TimeHeight(int size) => Math.Max(12, size / 2 - 2);

    public override void _EnterTree() => GameSettings.Changed += OnSettingChanged;

    public override void _ExitTree()
    {
        GameSettings.Changed -= OnSettingChanged;
        if (_saveIn > 0) { _saveIn = 0; GameSettings.Current.Save(); }
    }

    private void OnSettingChanged(string name)
    {
        if (Watched.Contains(name)) _shown = -1;
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("buff bar");
        if (_saveIn > 0 && (_saveIn -= delta) <= 0) GameSettings.Current.Save();

        _sinceTick += delta;
        int version = _version();
        if (version != _shown) { _shown = version; Rebuild(); }
        else if (_sinceTick >= 0.25) Tick();

        // Blink anything about to run out.
        float pulse = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin((float)Time.GetTicksMsec() / 1000f * Mathf.Pi));
        foreach (var aura in _auras) aura.Icon.Modulate = BuffList.IsExpiring(aura.Remaining) ? new Color(1, 1, 1, pulse) : Colors.White;
    }

    /// <summary>Writes settings.cfg a moment after the last wheel or tab change, so a run of wheel clicks writes once.</summary>
    private void SaveSoon() => _saveIn = SaveDelay;

    private static (ushort, ushort) Key(BuffList.Buff buff) => (buff.Spell.SpellId, buff.Spell.Layer);

    private void Tick()
    {
        _sinceTick = 0;
        var now = _source().ToDictionary(a => (a.Spell.SpellId, a.Spell.Layer));
        bool gone = false;
        foreach (var aura in _auras)
        {
            if (aura.Folded is { } folded)
            {
                if (folded.Any(b => !now.ContainsKey(Key(b)))) gone = true;
                continue;
            }
            if (!now.TryGetValue(Key(aura.Buff!), out var active)) { gone = true; continue; }
            aura.Remaining = active.Remaining;
            aura.Time!.Text = TimeText(aura.Buff!.Spell, active.Remaining);
            aura.Time.AddThemeColorOverride("font_color", BuffList.IsExpiring(active.Remaining) ? BuffTooltip.DebuffText : Palette.Gold);
        }
        if (gone) Rebuild(); // something wore off
    }

    private void Rebuild()
    {
        _sinceTick = 0;
        foreach (var aura in _auras) aura.Root.QueueFree();
        foreach (var tab in _tabs) tab.QueueFree();
        _auras.Clear();
        _tabs.Clear();

        var (buffs, debuffs) = BuffList.Group(BuffList.Visible(_source(), ShowItemSpells), id => Spells?.Spell(id)?.IsBeneficial);
        float y = 0;
        y = Place(Buffs, buffs, y);
        if (buffs.Count > 0 && debuffs.Count > 0) y += RowGap;
        y = Place(Debuffs, debuffs, y);
        CustomMinimumSize = new Vector2(0, y); // icons hang to the left of this control's (right) edge
    }

    /// <summary>
    /// Lays one section's icons right to left from this control's right edge, wrapping every
    /// <see cref="Section.PerRow"/>, or in one row with a "+N" when collapsed; its tab goes just
    /// right of the first icon.
    /// </summary>
    private float Place(Section section, IReadOnlyList<BuffList.Buff> list, float top)
    {
        if (list.Count == 0) return top;
        int size = section.IconSize, perRow = section.PerRow;
        bool compact = section.CompactTimers;
        int rowHeight = size + (compact ? 0 : TimeHeight(size)) + Gap;

        IReadOnlyList<BuffList.Buff> shown = list, folded = Array.Empty<BuffList.Buff>();
        if (section.Collapsed) (shown, folded) = BuffList.Fold(list, perRow);

        int count = shown.Count + (folded.Count > 0 ? 1 : 0);
        for (int i = 0; i < count; i++)
        {
            var aura = i < shown.Count ? MakeAura(section, shown[i], size, compact) : MakeFold(section, folded, size);
            int row = i / perRow, column = i % perRow;
            aura.Root.Position = new Vector2(-(column + 1) * (size + Gap), top + row * rowHeight);
            AddChild(aura.Root);
            _auras.Add(aura);
        }

        var tab = new BuffTab
        {
            Collapsed = section.Collapsed,
            Position = new Vector2(0, top),
            Size = new Vector2(TabWidth, size),
            TooltipText = $"{(section.Collapsed ? "Expand" : "Collapse")} {section.Noun}\n"
                + "Wheel over the icons: size  -  Ctrl+wheel: icons per row",
            Mouse = e => OnMouse(e, section, section.ToggleCollapsed),
        };
        AddChild(tab);
        _tabs.Add(tab);

        var sign = Sign(section.IsDebuff, size, -Math.Min(count, perRow) * (size + Gap), top);
        AddChild(sign);
        _tabs.Add(sign);

        int rows = (count + perRow - 1) / perRow;
        return top + rows * rowHeight;
    }

    /// <summary>Wheel resizes the section (Ctrl+wheel: icons per row); a left click runs <paramref name="click"/>.</summary>
    private static bool OnMouse(InputEvent e, Section section, Action? click)
    {
        if (e is not InputEventMouseButton b) return false;
        switch (b.ButtonIndex)
        {
            case MouseButton.WheelUp or MouseButton.WheelDown:
                if (b.Pressed)
                {
                    int dir = b.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
                    if (b.CtrlPressed) section.StepPerRow(dir);
                    else section.StepSize(dir);
                }
                return true;
            case MouseButton.Left when click is not null:
                if (b.Pressed) click();
                return true;
            default:
                return false;
        }
    }

    private Aura MakeAura(Section section, BuffList.Buff buff, int size, bool compact)
    {
        bool debuff = section.IsDebuff;
        var spell = buff.Spell;
        int timeHeight = compact ? 0 : TimeHeight(size);
        var root = new BuffIcon { Size = new Vector2(size, size + timeHeight), MouseFilter = MouseFilterEnum.Stop };
        var aura = new Aura(root) { Buff = buff, Remaining = buff.Top.Remaining };
        root.Card = () => BuffTooltip.Build(buff, aura.Remaining, debuff, Spells);
        root.TooltipText = BuffTooltip.PlainText(buff, buff.Top.Remaining, Spells?.Spell(spell.SpellId));
        root.Mouse = e => OnMouse(e, section, null);

        int border = debuff ? 2 : 1;
        root.AddChild(Frame(size, border, debuff ? DebuffEdge : spell.IsItemSpell ? ItemEdge : BuffEdge));

        var icon = new TextureRect
        {
            Texture = Spells?.Tile(spell.SpellId, size - border * 2),
            Position = new Vector2(border, border),
            Size = new Vector2(size - border * 2, size - border * 2),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(icon);
        aura.Icon = icon;

        var time = new Label { Text = TimeText(spell, buff.Top.Remaining), HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        if (compact)
        {
            // Small, on the icon's bottom edge, so a row is no taller than its icons.
            int font = Math.Clamp(size / 4 + 3, 8, 12);
            // Taller than a line so the label never grows past it; digits sit just above its bottom.
            int height = font * 2;
            time.Position = new Vector2(-Gap / 2, size - 1 - height);
            time.Size = new Vector2(size + Gap, height);
            time.VerticalAlignment = VerticalAlignment.Bottom;
            time.AddThemeFontSizeOverride("font_size", font);
            time.AddThemeConstantOverride("line_spacing", 0);
        }
        else
        {
            time.Position = new Vector2(-8, size);
            time.Size = new Vector2(size + 16, timeHeight);
            time.AddThemeFontSizeOverride("font_size", Math.Clamp(size / 3, 10, 14));
        }
        time.AddThemeColorOverride("font_color", BuffList.IsExpiring(buff.Top.Remaining) ? BuffTooltip.DebuffText : Palette.Gold);
        time.AddThemeColorOverride("font_outline_color", Colors.Black);
        time.AddThemeConstantOverride("outline_size", 3);
        root.AddChild(time);
        aura.Time = time;
        return aura;
    }

    /// <summary>The "+N" icon of a collapsed section: lists what it folds on hover, expands the section on click.</summary>
    private Aura MakeFold(Section section, IReadOnlyList<BuffList.Buff> folded, int size)
    {
        bool debuff = section.IsDebuff;
        var root = new BuffIcon { Size = new Vector2(size, size), MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
        var aura = new Aura(root) { Folded = folded, Remaining = double.PositiveInfinity };
        root.Card = () =>
        {
            var now = _source().ToDictionary(a => (a.Spell.SpellId, a.Spell.Layer), a => a.Remaining);
            return BuffTooltip.BuildFolded(folded, debuff, b => now.TryGetValue(Key(b), out var left) ? left : b.Top.Remaining, Spells);
        };
        root.TooltipText = BuffTooltip.PlainFolded(folded, debuff, Spells);
        root.Mouse = e => OnMouse(e, section, section.ToggleCollapsed);

        root.AddChild(Frame(size, debuff ? 2 : 1, debuff ? DebuffEdge : ItemEdge));
        var label = new Label
        {
            Text = $"+{folded.Count}",
            Size = new Vector2(size, size),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", Math.Clamp(size / 2 - 1, 9, 18));
        label.AddThemeColorOverride("font_color", debuff ? BuffTooltip.DebuffText : Palette.Gold);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 3);
        root.AddChild(label);
        aura.Icon = label;
        return aura;
    }

    private static Control Frame(int size, int border, Color edge) =>
        new AuraFrame { Size = new Vector2(size, size), Border = border, Edge = edge, MouseFilter = MouseFilterEnum.Ignore };

    /// <summary>
    /// An aura's frame: the ACUI filled slot piece scaled to the icon, with its edge drawn over it
    /// (red for a debuff, bronze for an item spell; buffs keep the slot's own dark edge).
    /// </summary>
    private sealed partial class AuraFrame : Control
    {
        public int Border { get; init; }
        public Color Edge { get; init; }

        public override void _Draw()
        {
            var box = new Rect2(Vector2.Zero, Size);
            HudArt.DrawSlot(this, box, HudArt.SlotKind.Filled, HudArt.SlotLook.Ready);
            if (Edge != BuffEdge)
            {
                DrawRect(box.Grow(-Border / 2f), Edge, filled: false, width: Border);
                if (Border >= 2) DrawRect(box.Grow(0.5f), new Color(0, 0, 0, 0.8f), filled: false, width: 1); // keeps red readable on any ground
            }
        }
    }

    /// <summary>
    /// The section's sign from AC's status bar, left of its first row: the blue beneficial star by
    /// the buffs, the red harmful one by the debuffs. Only a marker; the mouse passes through it.
    /// </summary>
    private static Control Sign(bool debuff, int size, float right, float top)
    {
        int box = Math.Max(12, (int)Math.Round(size * 0.7f));
        var sign = new SignMark { Piece = debuff ? "status_sym_harmful_red" : "status_sym_beneficial_blue", MouseFilter = MouseFilterEnum.Ignore };
        sign.Position = new Vector2(Mathf.Round(right - box - 3), Mathf.Round(top + (size - box) / 2f));
        sign.Size = new Vector2(box, box);
        return sign;
    }

    private sealed partial class SignMark : Control
    {
        public string Piece { get; init; } = "";

        public override void _Draw() => HudArt.DrawWhole(this, Piece, new Rect2(Vector2.Zero, Size), 6);
    }

    /// <summary>"12m" under a timed icon, "-5%" under vitae, nothing under item spells.</summary>
    private static string TimeText(Enchantment spell, double remaining) =>
        spell.IsVitae ? $"-{spell.VitaePenaltyPercent}%" : BuffList.ShortTime(remaining);

    /// <summary>
    /// The layout of the buff rows or the debuff rows. Each value follows its
    /// <see cref="GameSettings"/> counterpart until set here (previews set them; the game does
    /// not). The wheel and the tab change the setting, or the value set here if there is one.
    /// </summary>
    public sealed class Section
    {
        private readonly BuffBar _bar;
        private int? _iconSize, _perRow;
        private bool? _compactTimers, _collapsed;

        internal Section(BuffBar bar, bool debuff)
        {
            _bar = bar;
            IsDebuff = debuff;
        }

        public bool IsDebuff { get; }

        internal string Noun => IsDebuff ? "debuffs" : "buffs";

        private static GameSettings S => GameSettings.Current;

        /// <summary>Icon size in pixels (16-48).</summary>
        public int IconSize
        {
            get => _iconSize ?? (IsDebuff ? S.DebuffIconSize : S.BuffIconSize);
            set { _iconSize = Math.Clamp(value, GameSettings.MinBuffIconSize, GameSettings.MaxBuffIconSize); _bar._shown = -1; }
        }

        /// <summary>Icons per row before wrapping (6-20); a collapsed section shows one row of this many.</summary>
        public int PerRow
        {
            get => _perRow ?? (IsDebuff ? S.DebuffsPerRow : S.BuffsPerRow);
            set { _perRow = Math.Clamp(value, GameSettings.MinBuffsPerRow, GameSettings.MaxBuffsPerRow); _bar._shown = -1; }
        }

        /// <summary>Small time text on the icons instead of a line underneath.</summary>
        public bool CompactTimers
        {
            get => _compactTimers ?? (IsDebuff ? S.DebuffCompactTimers : S.BuffCompactTimers);
            set { _compactTimers = value; _bar._shown = -1; }
        }

        /// <summary>One row, item spells and the overflow folded into a "+N" icon.</summary>
        public bool Collapsed
        {
            get => _collapsed ?? (IsDebuff ? S.DebuffsCollapsed : S.BuffsCollapsed);
            set { _collapsed = value; _bar._shown = -1; }
        }

        internal void StepSize(int dir)
        {
            int size = Math.Clamp(IconSize + dir * SizeStep, GameSettings.MinBuffIconSize, GameSettings.MaxBuffIconSize);
            if (size == IconSize) return;
            if (_iconSize is not null) IconSize = size;
            else if (IsDebuff) { S.DebuffIconSize = size; _bar.SaveSoon(); }
            else { S.BuffIconSize = size; _bar.SaveSoon(); }
        }

        internal void StepPerRow(int dir)
        {
            int perRow = Math.Clamp(PerRow + dir, GameSettings.MinBuffsPerRow, GameSettings.MaxBuffsPerRow);
            if (perRow == PerRow) return;
            if (_perRow is not null) PerRow = perRow;
            else if (IsDebuff) { S.DebuffsPerRow = perRow; _bar.SaveSoon(); }
            else { S.BuffsPerRow = perRow; _bar.SaveSoon(); }
        }

        internal void ToggleCollapsed()
        {
            bool collapsed = !Collapsed;
            if (_collapsed is not null) Collapsed = collapsed;
            else if (IsDebuff) { S.DebuffsCollapsed = collapsed; _bar.SaveSoon(); }
            else { S.BuffsCollapsed = collapsed; _bar.SaveSoon(); }
        }
    }

    /// <summary>An icon that shows a <see cref="BuffTooltip"/> card in place of plain tooltip text and passes the wheel and clicks to the bar.</summary>
    private sealed partial class BuffIcon : Control
    {
        public Func<Control>? Card { get; set; }

        public Func<InputEvent, bool>? Mouse { get; set; }

        public override GodotObject? _MakeCustomTooltip(string forText) => Card?.Invoke();

        public override void _GuiInput(InputEvent e)
        {
            if (Mouse?.Invoke(e) == true) AcceptEvent();
        }
    }

    /// <summary>One icon on the bar: a spell, or (with <see cref="Folded"/>) a collapsed section's "+N".</summary>
    private sealed class Aura(Control root)
    {
        public Control Root { get; } = root;
        public BuffList.Buff? Buff { get; init; }
        public IReadOnlyList<BuffList.Buff>? Folded { get; init; }
        public Control Icon { get; set; } = null!;
        public Label? Time { get; set; }
        public double Remaining { get; set; }
    }
}
