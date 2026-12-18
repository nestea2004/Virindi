using Godot;

namespace Virindi.Ui;

/// <summary>
/// The look of every frame in one place. Windows and controls wear the ACUI art (see
/// <see cref="AcuiArt"/>: frame_thin windows on stone, red buttons, ACUI tabs, checks, sliders,
/// scrollbars and drop-downs, the tooltip bevel) in a WoW-style layout; text stays in the
/// readable sans face with AC's parchment and gold colours, and titles and headings use ACUI's
/// Quattrocento. Change it here, not in the frames.
/// </summary>
public static class Palette
{
    public static readonly Color PanelFill = new(0.06f, 0.06f, 0.08f, 0.86f);
    public static readonly Color PanelEdge = new(0.56f, 0.44f, 0.26f);
    public static readonly Color PanelEdgeBright = new(0.85f, 0.69f, 0.40f);
    public static readonly Color Text = new(0.93f, 0.88f, 0.76f);
    public static readonly Color TextDim = new(0.62f, 0.58f, 0.50f);
    public static readonly Color Gold = new(1.0f, 0.82f, 0.30f);

    public static readonly Color Health = new(0.78f, 0.14f, 0.12f);
    public static readonly Color Stamina = new(0.86f, 0.70f, 0.16f);
    public static readonly Color Mana = new(0.16f, 0.36f, 0.86f);

    public static readonly Color ChatSpeech = new(1f, 1f, 1f);
    public static readonly Color ChatTell = new(0.95f, 0.55f, 0.95f);
    public static readonly Color ChatChannel = new(0.55f, 0.85f, 1f);
    public static readonly Color ChatSystem = new(1f, 0.9f, 0.35f);
    public static readonly Color ChatCombat = new(1f, 0.45f, 0.40f);

    // ACUI colours (tokens.json).
    /// <summary>ACUI <c>ink</c>: regular and button text on the art.</summary>
    public static readonly Color Ink = Color.FromHtml("#F9F9F3");
    /// <summary>ACUI <c>gold</c>: window titles, tooltip titles, headings.</summary>
    public static readonly Color TitleGold = Color.FromHtml("#F6EAB3");
    /// <summary>ACUI <c>ink_disabled</c>.</summary>
    public static readonly Color InkDisabled = Color.FromHtml("#7D7A73");
    /// <summary>ACUI <c>thin_line</c>: every thin line inside a window.</summary>
    public static readonly Color ThinLine = Color.FromHtml("#907854");
    /// <summary>ACUI hover card: the line between sections.</summary>
    public static readonly Color SectionLine = Color.FromHtml("#544836");
    /// <summary>ACUI <c>focus</c>: the ground of selected text (at 35%).</summary>
    public static readonly Color Focus = Color.FromHtml("#6DD1FF");
    /// <summary>The ground under the stone of framed windows (ACUI's default Background Color, Oxblood).</summary>
    public static readonly Color Ground = Color.FromHtml("#1A0F0E");

    public static StyleBoxFlat Box(Color fill, Color edge, int border = 2, int radius = 4, int margin = 8)
    {
        var box = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = edge,
            ShadowColor = new Color(0, 0, 0, 0.5f),
            ShadowSize = 4,
        };
        box.SetBorderWidthAll(border);
        box.SetCornerRadiusAll(radius);
        box.SetContentMarginAll(margin);
        return box;
    }

    /// <summary>ACUI's thin border for unframed boxes: a 1 px <see cref="ThinLine"/> on a dark ground, corners rounded at 2.</summary>
    public static StyleBoxFlat ThinBox(Color? fill = null, int margin = 8)
    {
        var box = Box(fill ?? new Color(0.03f, 0.025f, 0.02f, 0.9f), ThinLine, border: 1, radius: 2, margin: margin);
        box.ShadowSize = 0;
        return box;
    }

    // ------------------------------------------------------------------ fonts

    private static Font? _serif, _serifBold, _title;

    /// <summary>Quattrocento Regular (ACUI's face, SIL OFL).</summary>
    public static Font Serif => _serif ??= LoadFont("Quattrocento-Regular.ttf");

    /// <summary>Quattrocento Bold.</summary>
    public static Font SerifBold => _serifBold ??= LoadFont("Quattrocento-Bold.ttf");

    /// <summary>Quattrocento Bold with the 0.04 em letter spacing of ACUI's window titles and headings.</summary>
    public static Font TitleFont => _title ??= new FontVariation { BaseFont = SerifBold, SpacingGlyph = 1 };

    private static Font LoadFont(string file)
    {
        string path = AcuiArt.Root + "fonts/" + file;
        var font = new FontFile();
        // The raw font (the project folder), else Godot's imported copy (an exported build).
        if (!Godot.FileAccess.FileExists(path) || font.LoadDynamicFont(path) != Error.Ok)
        {
            if (!ResourceLoader.Exists(path) || ResourceLoader.Load<FontFile>(path) is not { } imported) return ThemeDB.FallbackFont;
            font = (FontFile)imported.Duplicate();
        }
        font.Antialiasing = TextServer.FontAntialiasing.Gray;
        font.Hinting = TextServer.Hinting.Light;
        return font;
    }

    /// <summary>A window title: Quattrocento Bold in ACUI gold with a dark shadow.</summary>
    public static void StyleTitle(Label label, int size = 17)
    {
        label.AddThemeFontOverride("font", TitleFont);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", TitleGold);
        label.AddThemeConstantOverride("outline_size", 0);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.9f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
    }

    /// <summary>A heading inside a window: Quattrocento Bold in ACUI gold.</summary>
    public static void StyleHeading(Label label, int size = 16)
    {
        label.AddThemeFontOverride("font", TitleFont);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", TitleGold);
        label.AddThemeConstantOverride("outline_size", 0);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.85f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
    }

    /// <summary>
    /// The row across the top of a framed window, exactly the height of the title bar drawn by
    /// <see cref="AcuiArt.Window"/>: the title on the left; add the window's own controls after it.
    /// </summary>
    public static HBoxContainer TitleRow(string title, out Label label, int size = 17)
    {
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, AcuiWindowBox.TitleBarHeight - 2), MouseFilter = Control.MouseFilterEnum.Stop };
        bar.AddThemeConstantOverride("separation", 6);
        label = new Label { Text = title, VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        StyleTitle(label, size);
        bar.AddChild(label);
        return bar;
    }

    // ------------------------------------------------------------------ theme

    public static Theme CreateTheme()
    {
        var theme = new Theme { DefaultFontSize = 15 };

        theme.SetStylebox("panel", "PanelContainer", ThinBox(PanelFill));
        theme.SetStylebox("panel", "Panel", ThinBox(PanelFill));

        theme.SetColor("font_color", "Label", Text);
        theme.SetColor("font_outline_color", "Label", Colors.Black);
        theme.SetConstant("outline_size", "Label", 4);

        // Buttons: ACUI's red button (WoW's gold-on-red), with its hover, pressed and disabled looks.
        theme.SetStylebox("normal", "Button", AcuiArt.Nine("button_red", 12, 4, 12, 4));
        theme.SetStylebox("hover", "Button", AcuiArt.Nine("button_red_hover", 12, 4, 12, 4));
        theme.SetStylebox("pressed", "Button", AcuiArt.Nine("button_red_pressed", 12, 5, 12, 3));
        theme.SetStylebox("hover_pressed", "Button", AcuiArt.Nine("button_red_pressed", 12, 5, 12, 3));
        theme.SetStylebox("disabled", "Button", AcuiArt.Nine("button_red_disabled", 12, 4, 12, 4));
        theme.SetStylebox("focus", "Button", new StyleBoxEmpty());
        theme.SetColor("font_color", "Button", Gold);
        theme.SetColor("font_hover_color", "Button", Ink);
        theme.SetColor("font_pressed_color", "Button", Gold.Darkened(0.1f));
        theme.SetColor("font_hover_pressed_color", "Button", Ink);
        theme.SetColor("font_focus_color", "Button", Gold);
        theme.SetColor("font_disabled_color", "Button", InkDisabled);
        theme.SetColor("font_outline_color", "Button", new Color(0, 0, 0, 0.85f));
        theme.SetConstant("outline_size", "Button", 3);

        // Text inputs: the input bevel; the focused one gets a faint gold edge.
        theme.SetStylebox("normal", "LineEdit", AcuiArt.Nine("input", 9, 4, 9, 4));
        theme.SetStylebox("read_only", "LineEdit", AcuiArt.Nine("input", 9, 4, 9, 4));
        var focus = new StyleBoxFlat { DrawCenter = false, BorderColor = TitleGold with { A = 0.55f } };
        focus.SetBorderWidthAll(1);
        theme.SetStylebox("focus", "LineEdit", focus);
        theme.SetColor("font_color", "LineEdit", Ink);
        theme.SetColor("font_placeholder_color", "LineEdit", TextDim);
        theme.SetColor("caret_color", "LineEdit", TitleGold);
        theme.SetColor("selection_color", "LineEdit", Focus with { A = 0.35f });
        theme.SetStylebox("normal", "TextEdit", AcuiArt.Nine("input", 9, 6, 9, 6));
        theme.SetStylebox("focus", "TextEdit", focus);
        theme.SetColor("font_color", "TextEdit", Ink);
        theme.SetColor("selection_color", "TextEdit", Focus with { A = 0.35f });

        theme.SetStylebox("normal", "RichTextLabel", new StyleBoxEmpty());
        theme.SetColor("default_color", "RichTextLabel", Text);

        // Check boxes, radio buttons and toggles: ACUI's pictures (Godot has no hover icon, so hover tints the text).
        var none = new StyleBoxEmpty { ContentMarginLeft = 2, ContentMarginRight = 2, ContentMarginTop = 2, ContentMarginBottom = 2 };
        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            foreach (var state in new[] { "normal", "hover", "pressed", "focus", "hover_pressed", "disabled" })
                theme.SetStylebox(state, type, none);
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, TitleGold);
            theme.SetColor("font_pressed_color", type, Text);
            theme.SetColor("font_hover_pressed_color", type, TitleGold);
            theme.SetColor("font_focus_color", type, Text);
            theme.SetColor("font_disabled_color", type, InkDisabled);
            theme.SetConstant("h_separation", type, 6);
            theme.SetConstant("outline_size", type, 3);
            theme.SetColor("font_outline_color", type, new Color(0, 0, 0, 0.85f));
        }
        Icon(theme, "unchecked", "CheckBox", "check_off");
        Icon(theme, "checked", "CheckBox", "check_on");
        Icon(theme, "unchecked_disabled", "CheckBox", "check_disabled_off");
        Icon(theme, "checked_disabled", "CheckBox", "check_disabled_on");
        Icon(theme, "radio_unchecked", "CheckBox", "radio_off");
        Icon(theme, "radio_checked", "CheckBox", "radio_on");
        Icon(theme, "radio_unchecked_disabled", "CheckBox", "radio_disabled_off");
        Icon(theme, "radio_checked_disabled", "CheckBox", "radio_disabled_on");
        Icon(theme, "unchecked", "CheckButton", "toggle_off");
        Icon(theme, "checked", "CheckButton", "toggle_on");
        Icon(theme, "unchecked_disabled", "CheckButton", "toggle_disabled_off");
        Icon(theme, "checked_disabled", "CheckButton", "toggle_disabled_on");
        Icon(theme, "unchecked_mirrored", "CheckButton", "toggle_off");
        Icon(theme, "checked_mirrored", "CheckButton", "toggle_on");

        // Drop-downs: the drop face (its arrow drawn separately, so the face can be any height) and drop_list.
        theme.SetStylebox("normal", "OptionButton", AcuiArt.DropFace("drop_ready"));
        theme.SetStylebox("hover", "OptionButton", AcuiArt.DropFace("drop_hover"));
        theme.SetStylebox("pressed", "OptionButton", AcuiArt.DropFace("drop_open"));
        theme.SetStylebox("hover_pressed", "OptionButton", AcuiArt.DropFace("drop_open"));
        theme.SetStylebox("disabled", "OptionButton", AcuiArt.DropFace("drop_held"));
        theme.SetStylebox("focus", "OptionButton", new StyleBoxEmpty());
        if (AcuiArt.DropArrow() is { } arrow) theme.SetIcon("arrow", "OptionButton", arrow);
        theme.SetConstant("arrow_margin", "OptionButton", 6);
        theme.SetColor("font_color", "OptionButton", Ink);
        theme.SetColor("font_hover_color", "OptionButton", TitleGold);
        theme.SetColor("font_focus_color", "OptionButton", Ink);
        theme.SetColor("font_pressed_color", "OptionButton", Ink);
        theme.SetColor("font_hover_pressed_color", "OptionButton", TitleGold);
        theme.SetColor("font_disabled_color", "OptionButton", InkDisabled);

        theme.SetStylebox("panel", "PopupMenu", AcuiArt.Nine("drop_list", 4));
        theme.SetStylebox("hover", "PopupMenu", AcuiArt.Nine("drop_row_hover", 6, 2, 6, 2));
        theme.SetStylebox("separator", "PopupMenu", AcuiArt.Nine("hairline", 0, 1, 0, 1));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", TitleGold);
        theme.SetColor("font_disabled_color", "PopupMenu", InkDisabled);
        theme.SetConstant("v_separation", "PopupMenu", 8);
        theme.SetConstant("item_start_padding", "PopupMenu", 8);
        theme.SetConstant("item_end_padding", "PopupMenu", 8);
        Icon(theme, "radio_checked", "PopupMenu", "radio_on");
        Icon(theme, "radio_unchecked", "PopupMenu", "radio_off");
        Icon(theme, "checked", "PopupMenu", "check_on");
        Icon(theme, "unchecked", "PopupMenu", "check_off");

        // Tabs: ACUI's page tabs over a page edged by tab_line.
        foreach (var type in new[] { "TabContainer", "TabBar" })
        {
            theme.SetStylebox("tab_selected", type, AcuiArt.Nine("tab_selected", 16, 7, 16, 5));
            theme.SetStylebox("tab_unselected", type, AcuiArt.Nine("tab_ready", 16, 7, 16, 5));
            theme.SetStylebox("tab_hovered", type, AcuiArt.Nine("tab_hover", 16, 7, 16, 5));
            theme.SetStylebox("tab_disabled", type, AcuiArt.Nine("tab_held", 16, 7, 16, 5));
            theme.SetStylebox("tab_focus", type, new StyleBoxEmpty());
            theme.SetColor("font_selected_color", type, TitleGold);
            theme.SetColor("font_unselected_color", type, TextDim);
            theme.SetColor("font_hovered_color", type, Ink);
            theme.SetColor("font_disabled_color", type, InkDisabled);
            theme.SetColor("font_outline_color", type, new Color(0, 0, 0, 0.8f));
            theme.SetConstant("outline_size", type, 2);
            theme.SetFont("font", type, TitleFont);
            theme.SetFontSize("font_size", type, 16);
            theme.SetConstant("tab_separation", type, 2);
        }
        theme.SetStylebox("panel", "TabContainer", TabPage());
        theme.SetStylebox("tabbar_background", "TabContainer", new StyleBoxEmpty());

        // Scrollbars: the standard kind, gold handle on a blue track with its caps.
        theme.SetStylebox("scroll", "VScrollBar", AcuiArt.Nine("scroll_track", 0, 4, 0, 4));
        theme.SetStylebox("scroll_focus", "VScrollBar", AcuiArt.Nine("scroll_track", 0, 4, 0, 4));
        theme.SetStylebox("grabber", "VScrollBar", AcuiArt.Nine("scroll_thumb_ready", 0, 6, 0, 6));
        theme.SetStylebox("grabber_highlight", "VScrollBar", AcuiArt.Nine("scroll_thumb_hover", 0, 6, 0, 6));
        theme.SetStylebox("grabber_pressed", "VScrollBar", AcuiArt.Nine("scroll_thumb_held", 0, 6, 0, 6));
        Icon(theme, "decrement", "VScrollBar", "scroll_cap_up_ready", 0);
        Icon(theme, "decrement_highlight", "VScrollBar", "scroll_cap_up_hover", 0);
        Icon(theme, "decrement_pressed", "VScrollBar", "scroll_cap_up_held", 0);
        Icon(theme, "increment", "VScrollBar", "scroll_cap_down_ready", 0);
        Icon(theme, "increment_highlight", "VScrollBar", "scroll_cap_down_hover", 0);
        Icon(theme, "increment_pressed", "VScrollBar", "scroll_cap_down_held", 0);
        theme.SetStylebox("scroll", "HScrollBar", AcuiArt.Nine("hscroll_track", 4, 0, 4, 0));
        theme.SetStylebox("scroll_focus", "HScrollBar", AcuiArt.Nine("hscroll_track", 4, 0, 4, 0));
        theme.SetStylebox("grabber", "HScrollBar", AcuiArt.Nine("hscroll_thumb_ready", 6, 0, 6, 0));
        theme.SetStylebox("grabber_highlight", "HScrollBar", AcuiArt.Nine("hscroll_thumb_hover", 6, 0, 6, 0));
        theme.SetStylebox("grabber_pressed", "HScrollBar", AcuiArt.Nine("hscroll_thumb_held", 6, 0, 6, 0));
        Icon(theme, "decrement", "HScrollBar", "hscroll_cap_left_ready", 0);
        Icon(theme, "decrement_highlight", "HScrollBar", "hscroll_cap_left_hover", 0);
        Icon(theme, "decrement_pressed", "HScrollBar", "hscroll_cap_left_held", 0);
        Icon(theme, "increment", "HScrollBar", "hscroll_cap_right_ready", 0);
        Icon(theme, "increment_highlight", "HScrollBar", "hscroll_cap_right_hover", 0);
        Icon(theme, "increment_pressed", "HScrollBar", "hscroll_cap_right_held", 0);
        theme.SetStylebox("panel", "ScrollContainer", new StyleBoxEmpty());

        // Sliders: the track at its art's height, the handle with its hover look.
        theme.SetStylebox("slider", "HSlider", AcuiArt.Nine("slider_track", 4, 11, 4, 11));
        theme.SetStylebox("grabber_area", "HSlider", new StyleBoxEmpty());
        theme.SetStylebox("grabber_area_highlight", "HSlider", new StyleBoxEmpty());
        Icon(theme, "grabber", "HSlider", "slider_handle_ready", 4);
        Icon(theme, "grabber_highlight", "HSlider", "slider_handle_hover", 4);
        Icon(theme, "grabber_disabled", "HSlider", "slider_handle_ready", 4);

        // Lists and trees: list_box with ACUI's row looks.
        foreach (var type in new[] { "ItemList", "Tree" })
        {
            theme.SetStylebox("panel", type, AcuiArt.ListBox(4));
            theme.SetStylebox("focus", type, new StyleBoxEmpty());
            theme.SetStylebox("selected", type, AcuiArt.Row("selected"));
            theme.SetStylebox("selected_focus", type, AcuiArt.Row("selected"));
            theme.SetStylebox("hovered", type, AcuiArt.Row("hover"));
            theme.SetStylebox("cursor", type, new StyleBoxEmpty());
            theme.SetStylebox("cursor_unfocused", type, new StyleBoxEmpty());
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_selected_color", type, TitleGold);
            theme.SetColor("font_hovered_color", type, Ink);
            theme.SetColor("guide_color", type, ThinLine with { A = 0.35f });
        }
        theme.SetStylebox("title_button_normal", "Tree", new StyleBoxEmpty { ContentMarginLeft = 6, ContentMarginTop = 4, ContentMarginBottom = 4 });
        theme.SetStylebox("title_button_hover", "Tree", new StyleBoxEmpty { ContentMarginLeft = 6, ContentMarginTop = 4, ContentMarginBottom = 4 });
        theme.SetStylebox("title_button_pressed", "Tree", new StyleBoxEmpty { ContentMarginLeft = 6, ContentMarginTop = 4, ContentMarginBottom = 4 });
        theme.SetColor("title_button_color", "Tree", TitleGold);

        // Tooltips: ACUI's tooltip bevel, wrapped to the text.
        theme.SetStylebox("panel", "TooltipPanel", AcuiArt.Tooltip(10, 5));
        theme.SetColor("font_color", "TooltipLabel", Ink);
        theme.SetFontSize("font_size", "TooltipLabel", 13);
        theme.SetConstant("outline_size", "TooltipLabel", 0);

        // Lines: the hairline.
        theme.SetStylebox("separator", "HSeparator", AcuiArt.Nine("hairline", 0, 1, 0, 1));
        theme.SetConstant("separation", "HSeparator", 8);
        theme.SetColor("color", "HSeparator", ThinLine);

        return theme;
    }

    /// <summary>A tab page: the tab row's line across its top over a faint sunk ground.</summary>
    private static StyleBox TabPage()
    {
        var page = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.22f), BorderColor = ThinLine with { A = 0.55f } };
        page.SetBorderWidthAll(1);
        page.BorderWidthTop = 3;
        page.BorderColor = ThinLine;
        page.SetContentMarginAll(14);
        return page;
    }

    private static void Icon(Theme theme, string name, string type, string piece, int keepPad = 2)
    {
        if (AcuiArt.Trimmed(piece, keepPad) is { } texture) theme.SetIcon(name, type, texture);
    }
}
