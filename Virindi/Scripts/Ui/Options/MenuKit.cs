using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// The look of AC++'s main menu window pages, from ACUI's layout files (layouts/windows/settings,
/// community, world): body text Quattrocento 15 in <see cref="Ink"/>, headings bold 18 gold with the
/// marker and the heading line, values bold 15 green, red buttons 32 high with a shadowed label,
/// check rows 21, slider rows 47, drop-down rows 32, and tables of 29-high rows on a list box.
/// Used by the settings, community and world windows and the question windows. Main thread only.
/// </summary>
public static class MenuKit
{
    public static readonly Color Ink = Color.FromHtml("#F9F9F3");
    public static readonly Color Gold = Color.FromHtml("#F6EAB3");
    public static readonly Color Muted = Color.FromHtml("#A8A49A");
    public static readonly Color Value = Color.FromHtml("#79D279");
    public static readonly Color Disabled = Color.FromHtml("#7D7A73");
    public static readonly Color Placeholder = Color.FromHtml("#F9F9F359");
    public static readonly Color TableHead = Color.FromHtml("#CAB06D");
    public static readonly Color TableGround = Color.FromHtml("#070708");
    public static readonly Color RowHover = Color.FromHtml("#141416");
    public static readonly Color RowSelected = Color.FromHtml("#1F1F22");
    public static readonly Color Line = Color.FromHtml("#907854");
    public static readonly Color Warning = Color.FromHtml("#E6C85A");

    public const int BodySize = 15;
    public const int HeadingSize = 18;
    public const int ButtonHeight = 32;
    public const int CheckRow = 21;
    public const int SliderRow = 47;
    public const int DropRow = 32;
    public const int TableRow = 29;

    private static Theme? _theme;

    /// <summary>The base theme with AC++'s page text and controls.</summary>
    public static Theme Theme => _theme ??= CreateTheme();

    private static Theme CreateTheme()
    {
        var theme = Palette.CreateTheme();
        theme.DefaultFont = Palette.Serif;
        theme.DefaultFontSize = BodySize;
        theme.SetColor("font_color", "Label", Ink);
        theme.SetConstant("outline_size", "Label", 0);
        theme.SetColor("color", "HSeparator", Line);

        // Buttons: the red button, a 15 px label in ink with a shadow 1 below (no outline).
        foreach (var type in new[] { "Button", "OptionButton", "CheckBox", "CheckButton", "LineEdit" })
            theme.SetFont("font", type, Palette.Serif);
        theme.SetStylebox("normal", "Button", AcuiArt.Nine("button_red", 10, 6, 10, 6));
        theme.SetStylebox("hover", "Button", AcuiArt.Nine("button_red_hover", 10, 6, 10, 6));
        theme.SetStylebox("pressed", "Button", AcuiArt.Nine("button_red_pressed", 10, 7, 10, 5));
        theme.SetStylebox("hover_pressed", "Button", AcuiArt.Nine("button_red_pressed", 10, 7, 10, 5));
        theme.SetStylebox("disabled", "Button", AcuiArt.Nine("button_red_disabled", 10, 6, 10, 6));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(c, "Button", Ink);
        theme.SetColor("font_disabled_color", "Button", Disabled);
        theme.SetConstant("outline_size", "Button", 0);

        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            theme.SetColor("font_color", type, Ink);
            theme.SetColor("font_pressed_color", type, Ink);
            theme.SetColor("font_hover_color", type, Gold);
            theme.SetColor("font_hover_pressed_color", type, Gold);
            theme.SetColor("font_focus_color", type, Ink);
            theme.SetColor("font_disabled_color", type, Disabled);
            theme.SetConstant("outline_size", type, 0);
            // The label starts 28 from the box's left: the 20 box and 8.
            theme.SetConstant("h_separation", type, 8);
            var none = new StyleBoxEmpty();
            foreach (var state in new[] { "normal", "hover", "pressed", "focus", "hover_pressed", "disabled" })
                theme.SetStylebox(state, type, none);
        }
        Icon(theme, "unchecked", "CheckBox", "check_off");
        Icon(theme, "checked", "CheckBox", "check_on");
        Icon(theme, "unchecked_disabled", "CheckBox", "check_disabled_off");
        Icon(theme, "checked_disabled", "CheckBox", "check_disabled_on");
        Icon(theme, "unchecked", "CheckButton", "toggle_off");
        Icon(theme, "checked", "CheckButton", "toggle_on");
        Icon(theme, "unchecked_disabled", "CheckButton", "toggle_disabled_off");
        Icon(theme, "checked_disabled", "CheckButton", "toggle_disabled_on");

        // Fields: the input bevel, 32 high, text 11 in; the placeholder in faded ink.
        theme.SetStylebox("normal", "LineEdit", AcuiArt.Nine("input", 11, 6, 11, 6));
        theme.SetStylebox("read_only", "LineEdit", AcuiArt.Nine("input", 11, 6, 11, 6));
        theme.SetColor("font_placeholder_color", "LineEdit", Placeholder);
        theme.SetColor("font_color", "LineEdit", Ink);

        theme.SetColor("font_color", "OptionButton", Ink);
        theme.SetConstant("outline_size", "OptionButton", 0);
        theme.SetColor("font_color", "PopupMenu", Ink);
        theme.SetFont("font", "PopupMenu", Palette.Serif);
        theme.SetFontSize("font_size", "PopupMenu", BodySize);

        theme.SetFont("font", "TooltipLabel", Palette.Serif);
        return theme;
    }

    private static void Icon(Theme theme, string name, string type, string piece)
    {
        if (AcuiArt.Trimmed(piece) is { } texture) theme.SetIcon(name, type, texture);
    }

    // ------------------------------------------------------------------ text

    /// <summary>Body text (Quattrocento 15), or bold, in <paramref name="colour"/> (ink).</summary>
    public static Label Text(string text, Color? colour = null, bool bold = false, int size = BodySize)
    {
        var label = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", bold ? Palette.SerifBold : Palette.Serif);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour ?? Ink);
        label.AddThemeConstantOverride("outline_size", 0);
        return label;
    }

    /// <summary>Gives a label the shadow 1 below that headings and button labels have.</summary>
    public static T Shadow<T>(T label) where T : Control
    {
        label.AddThemeColorOverride("font_shadow_color", Colors.Black);
        label.AddThemeConstantOverride("shadow_offset_x", 0);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        return label;
    }

    /// <summary>A heading 20 high: the marker, bold 18 gold text 15 in, and the line to the right edge.</summary>
    public static MenuHeading Heading(string text) => new(text);

    /// <summary>
    /// A button in the red look, 32 high and as wide as its label plus 19 a side, at least
    /// <paramref name="min"/> (96).
    /// </summary>
    public static Button Button(string text, Action? pressed = null, float min = 96, bool low = false)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        if (low)
        {
            button.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_red_low", 10, 6, 10, 6));
            button.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_red_low_hover", 10, 6, 10, 6));
            button.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_red_low_pressed", 10, 7, 10, 5));
            button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_red_low_pressed", 10, 7, 10, 5));
            button.AddThemeStyleboxOverride("disabled", AcuiArt.Nine("button_red_low_disabled", 10, 6, 10, 6));
        }
        Shadow(button);
        float width = Palette.Serif.GetStringSize(text, HorizontalAlignment.Left, -1, BodySize).X + 38;
        button.CustomMinimumSize = new Vector2(MathF.Max(min, MathF.Ceiling(width)), ButtonHeight);
        if (pressed is not null) button.Pressed += pressed;
        return button;
    }

    /// <summary>A check box row, 21 high (the 20 box, the label 28 from its left).</summary>
    public static CheckBox Check(string text, bool on, Action<bool>? changed = null)
    {
        var box = new CheckBox { Text = text, ButtonPressed = on, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, CheckRow) };
        if (changed is not null) box.Toggled += v => changed(v);
        return box;
    }

    /// <summary>A field 32 high with its placeholder.</summary>
    public static LineEdit Field(string placeholder, float width = 0, int maxLength = 0)
    {
        var field = new LineEdit { PlaceholderText = placeholder, CustomMinimumSize = new Vector2(width, ButtonHeight), MaxLength = maxLength };
        return field;
    }

    /// <summary>The list box (a scroll box's or a table's frame), its content <paramref name="inset"/> in.</summary>
    public static PanelContainer ListBox(float inset = 0)
    {
        var box = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        var style = AcuiArt.Nine("list_box", inset);
        box.AddThemeStyleboxOverride("panel", style);
        return box;
    }

    /// <summary>A scroll box: the list box with a vertical scroll area, its bar against the box's right edge.</summary>
    public static (PanelContainer Box, ScrollContainer Scroll) ScrollBox(bool dark = false)
    {
        var box = ListBox();
        if (dark) box.AddThemeStyleboxOverride("panel", DarkListBox());
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        box.AddChild(scroll);
        return (box, scroll);
    }

    /// <summary>The list box over the tables' own ground (#070708).</summary>
    public static StyleBox DarkListBox()
    {
        var layered = new AcuiLayeredBox();
        layered.Layers.Add((new StyleBoxFlat { BgColor = TableGround }, 1));
        layered.Layers.Add((AcuiArt.Nine("list_box", 0), 0));
        return layered;
    }

    // ------------------------------------------------------------------ the thin border

    /// <summary>
    /// ACUI's thin border round <paramref name="r"/> (the outer edge): a dark line outside, the thin
    /// gold line inside, and the rounding pixels at the corners.
    /// </summary>
    public static void DrawThinBorder(CanvasItem item, Rect2 r)
    {
        var dark = new Color(0, 0, 0, 0.85f);
        float x = r.Position.X, y = r.Position.Y, w = r.Size.X, h = r.Size.Y;
        item.DrawRect(new Rect2(x + 2, y, w - 4, 1), dark);
        item.DrawRect(new Rect2(x + 2, y + h - 1, w - 4, 1), dark);
        item.DrawRect(new Rect2(x, y + 2, 1, h - 4), dark);
        item.DrawRect(new Rect2(x + w - 1, y + 2, 1, h - 4), dark);
        item.DrawRect(new Rect2(x + 2, y + 1, w - 4, 1), Line);
        item.DrawRect(new Rect2(x + 2, y + h - 2, w - 4, 1), Line);
        item.DrawRect(new Rect2(x + 1, y + 2, 1, h - 4), Line);
        item.DrawRect(new Rect2(x + w - 2, y + 2, 1, h - 4), Line);
        foreach (var (cx, cy, dx, dy) in new[] { (x, y, 1, 1), (x + w - 1, y, -1, 1), (x, y + h - 1, 1, -1), (x + w - 1, y + h - 1, -1, -1) })
        {
            item.DrawRect(new Rect2(cx, cy, 1, 1), new Color(0, 0, 0, 0.27f));
            item.DrawRect(new Rect2(cx + dx, cy, 1, 1), new Color(0, 0, 0, 0.78f));
            item.DrawRect(new Rect2(cx, cy + dy, 1, 1), new Color(0, 0, 0, 0.78f));
            item.DrawRect(new Rect2(cx + dx, cy + dy, 1, 1), dark);
            item.DrawRect(new Rect2(cx + dx, cy + dy, 1, 1), Line with { A = 0.79f });
        }
    }

    // ------------------------------------------------------------------ tab pieces

    private static readonly Dictionary<string, StyleBoxTexture?> Tabs = new();

    /// <summary>
    /// A tab piece's frame alone (its pixels where red is above blue by more than 4) or its face
    /// mask (black with the face's alpha), nine-sliced as the manifest says. AC++ draws a tab as the
    /// ground darkened through the mask, then the frame.
    /// </summary>
    public static StyleBoxTexture? TabPart(string piece, bool frame)
    {
        string key = piece + (frame ? "#frame" : "#mask");
        if (Tabs.TryGetValue(key, out var cached)) return cached;
        StyleBoxTexture? box = null;
        string path = AcuiArt.Root + "100/" + piece + ".png";
        if (AcuiArt.Has(path) && AcuiArt.Info(piece) is { } p)
        {
            var image = AcuiArt.LoadPng(path) ?? Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            image.Convert(Image.Format.Rgba8);
            for (int py = 0; py < image.GetHeight(); py++)
            for (int px = 0; px < image.GetWidth(); px++)
            {
                var c = image.GetPixel(px, py);
                bool isFrame = c.R8 - c.B8 > 4 && c.A > 0;
                image.SetPixel(px, py, frame ? (isFrame ? c : Colors.Transparent) : (isFrame ? Colors.Transparent : new Color(0, 0, 0, c.A)));
            }
            box = new StyleBoxTexture
            {
                Texture = ImageTexture.CreateFromImage(image),
                TextureMarginLeft = p.Left, TextureMarginTop = p.Top, TextureMarginRight = p.Right, TextureMarginBottom = p.Bottom,
            };
        }
        Tabs[key] = box;
        return box;
    }
}

/// <summary>
/// A page heading as AC++ draws it: the diamond marker, the title in bold 18 gold with its shadow
/// 15 to the right of the marker's box, and the heading line from 4 after the title to the right
/// edge. With <see cref="Tail"/> &gt; 0 the line is the hairline up to the last Tail pixels, which
/// fade out in the heading line (headings that carry buttons on the line: Dereth, Destination).
/// </summary>
public partial class MenuHeading : Control
{
    private readonly string _text;

    public MenuHeading(string text)
    {
        _text = text;
        CustomMinimumSize = new Vector2(0, 22);
        MouseFilter = MouseFilterEnum.Ignore;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    /// <summary>The heading's own height; the control may be taller (the room under it).</summary>
    private const float Line = 20;

    public float Tail { get; set; }

    /// <summary>Room kept clear at the right end of the line (for a note on the heading's line).</summary>
    public float RightInset { get; set; }

    /// <summary>Where the title ends (the line starts 4 later).</summary>
    public float TextEnd => 15 + Palette.SerifBold.GetStringSize(_text, HorizontalAlignment.Left, -1, MenuKit.HeadingSize).X;

    public override void _Draw()
    {
        if (AcuiArt.Get("heading_marker") is { } marker) DrawTexture(marker, new Vector2(-6, -6));
        var font = Palette.SerifBold;
        float baseline = (Line - font.GetHeight(MenuKit.HeadingSize)) / 2 + font.GetAscent(MenuKit.HeadingSize) + 0.5f;
        DrawString(font, new Vector2(15, baseline + 1), _text, HorizontalAlignment.Left, -1, MenuKit.HeadingSize, Colors.Black);
        DrawString(font, new Vector2(15, baseline), _text, HorizontalAlignment.Left, -1, MenuKit.HeadingSize, MenuKit.Gold);
        float from = MathF.Round(TextEnd + 4), y = Line / 2 - 1, end = Size.X - RightInset;
        if (from >= end) return;
        if (Tail > 0 && AcuiArt.Get("hairline") is { } hair)
        {
            float split = MathF.Max(from, end - Tail);
            DrawTextureRect(hair, new Rect2(from, y, split - from, 2), false);
            from = split;
        }
        if (AcuiArt.Get("heading_line") is { } line) DrawTextureRect(line, new Rect2(from, y, end - from, 2), false);
    }
}

/// <summary>
/// A slider row, 47 high: the label at the left and the value bold green at the right on the
/// first 17, the slider track (22) under them 6 lower.
/// </summary>
public partial class MenuSlider : Control
{
    public readonly HSlider Slider;
    private readonly Label _value;
    private readonly Func<double, string> _format;

    public MenuSlider(string label, double min, double max, double step, double value, Func<double, string> format)
    {
        _format = format;
        CustomMinimumSize = new Vector2(0, MenuKit.SliderRow);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Pass;
        var name = MenuKit.Text(label);
        name.SetAnchorsPreset(LayoutPreset.TopWide);
        name.OffsetBottom = 17;
        AddChild(name);
        _value = MenuKit.Text("", MenuKit.Value, bold: true);
        _value.HorizontalAlignment = HorizontalAlignment.Right;
        _value.SetAnchorsPreset(LayoutPreset.TopWide);
        _value.OffsetBottom = 17;
        AddChild(_value);
        Slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = value, FocusMode = FocusModeEnum.None };
        Slider.SetAnchorsPreset(LayoutPreset.TopWide);
        Slider.OffsetTop = 23;
        Slider.OffsetBottom = 45;
        AddChild(Slider);
        Slider.ValueChanged += v => _value.Text = _format(v);
        _value.Text = format(Slider.Value);
    }

    public new string TooltipText
    {
        get => Slider.TooltipText;
        set { Slider.TooltipText = value; base.TooltipText = value; }
    }
}

/// <summary>A drop-down row, 32 high: the label at the left, the drop-down at the right edge.</summary>
public partial class MenuChoice : HBoxContainer
{
    public readonly OptionButton Drop;

    public MenuChoice(string label, string[] items, int selected, float width)
    {
        CustomMinimumSize = new Vector2(0, MenuKit.DropRow);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var name = MenuKit.Text(label);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(name);
        Drop = new OptionButton { CustomMinimumSize = new Vector2(width, MenuKit.DropRow), FocusMode = FocusModeEnum.None, ClipText = true };
        foreach (var item in items) Drop.AddItem(item);
        Drop.Selected = Math.Clamp(selected, 0, Math.Max(0, items.Length - 1));
        AddChild(Drop);
    }
}

/// <summary>
/// A table as the community pages and the key list draw it: on the list box, a head row (bold 15
/// in the head's gold, a thin line under it) that stays put, then rows <see cref="RowHeight"/>
/// high, hovered rows on #141416 and the selected one on #1F1F22. Each cell is text or a control.
/// </summary>
public partial class MenuTable : PanelContainer
{
    private readonly (string Title, float Width)[] _columns;
    private readonly VBoxContainer _rows;
    public readonly ScrollContainer Scroll;
    private TableLine? _selected;

    /// <summary>A row was clicked (its tag).</summary>
    public event Action<object?>? Selected;

    public int RowHeight { get; init; } = MenuKit.TableRow;

    /// <summary>Columns: title and width (0 = the rest).</summary>
    public MenuTable(params (string Title, float Width)[] columns) : this(true, columns) { }

    /// <summary>Columns: title and width (0 = the rest); <paramref name="head"/>: draw the head row.</summary>
    public MenuTable(bool head, params (string Title, float Width)[] columns)
    {
        _columns = columns;
        AddThemeStyleboxOverride("panel", MenuKit.DarkListBox());
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 0);
        AddChild(stack);
        if (head) stack.AddChild(new HeadRow(this) { CustomMinimumSize = new Vector2(0, 29) });
        Scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        stack.AddChild(Scroll);
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 0);
        Scroll.AddChild(_rows);
    }

    public object? SelectedTag => _selected?.Tag;

    public void Clear()
    {
        _selected = null;
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
    }

    /// <summary>Adds a row: one cell per column, a string (with its colour) or a control.</summary>
    public Control Add(object? tag, params (object Cell, Color? Colour)[] cells)
    {
        var line = new TableLine(this, tag) { CustomMinimumSize = new Vector2(0, RowHeight) };
        float x = 8;
        bool fromRight = false; // the columns after the one that takes the rest
        for (int i = 0; i < _columns.Length && i < cells.Length; i++)
        {
            float width = _columns[i].Width;
            Control cell = cells[i].Cell is Control c ? c : MenuKit.Text(cells[i].Cell.ToString() ?? "", cells[i].Colour);
            if (cell is Label l) { l.ClipText = true; l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; }
            cell.Position = new Vector2(x, 0);
            cell.Size = new Vector2(width > 0 ? width - 12 : 0, RowHeight);
            if (width <= 0)
            {
                fromRight = true;
                x = -8 - _columns.Skip(i + 1).Sum(c => c.Width);
                cell.AnchorRight = 1; cell.OffsetRight = x; cell.OffsetTop = 0; cell.OffsetBottom = RowHeight;
            }
            else
            {
                float y = cell is Label ? 0 : (RowHeight - cell.CustomMinimumSize.Y) / 2;
                cell.AnchorLeft = cell.AnchorRight = fromRight ? 1 : 0;
                (cell.OffsetLeft, cell.OffsetRight, cell.OffsetTop, cell.OffsetBottom) = (x, x + width - 12, y, y + RowHeight);
            }
            line.AddChild(cell);
            x += Math.Max(0, width);
        }
        _rows.AddChild(line);
        return line;
    }

    /// <summary>Selects the row with <paramref name="tag"/> (by Equals), if any.</summary>
    public void Select(object? tag)
    {
        foreach (var child in _rows.GetChildren())
            if (child is TableLine line && Equals(line.Tag, tag)) { Pick(line, raise: false); return; }
    }

    private void Pick(TableLine line, bool raise)
    {
        var old = _selected;
        _selected = line;
        old?.QueueRedraw();
        line.QueueRedraw();
        if (raise) Selected?.Invoke(line.Tag);
    }

    private partial class HeadRow(MenuTable table) : Control
    {
        public override void _Draw()
        {
            float x = 8;
            var font = Palette.SerifBold;
            float baseline = (28 - font.GetHeight(MenuKit.BodySize)) / 2 + font.GetAscent(MenuKit.BodySize);
            foreach (var (title, width) in table._columns)
            {
                DrawString(font, new Vector2(x, baseline), title, HorizontalAlignment.Left, -1, MenuKit.BodySize, MenuKit.TableHead);
                x += width;
            }
            DrawRect(new Rect2(0, 28, Size.X, 1), MenuKit.Line);
        }
    }

    private partial class TableLine : Control
    {
        private readonly MenuTable _table;
        private bool _hover;
        public object? Tag { get; }

        public TableLine(MenuTable table, object? tag)
        {
            _table = table;
            Tag = tag;
            MouseFilter = MouseFilterEnum.Pass;
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseEntered += () => { _hover = true; QueueRedraw(); };
            MouseExited += () => { _hover = false; QueueRedraw(); };
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) _table.Pick(this, raise: true);
        }

        public override void _Draw()
        {
            if (_table._selected == this) DrawRect(new Rect2(Vector2.Zero, Size), MenuKit.RowSelected);
            else if (_hover) DrawRect(new Rect2(Vector2.Zero, Size), MenuKit.RowHover);
        }
    }
}
