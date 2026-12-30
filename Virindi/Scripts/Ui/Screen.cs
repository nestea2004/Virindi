using Godot;

namespace Virindi.Ui;

/// <summary>Helpers shared by the full-window menu screens.</summary>
public static class Screen
{
    /// <summary>A full-window control with the client theme and a dark gradient backdrop.</summary>
    public static Control Backdrop(Control root)
    {
        root.Theme = Palette.CreateTheme();
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        root.AddChild(MenuGradient());
        return root;
    }

    public static TextureRect MenuGradient()
    {
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(0.10f, 0.09f, 0.12f));
        gradient.SetColor(1, new Color(0.02f, 0.02f, 0.03f));
        var texture = new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0.5f, 0f), FillTo = new Vector2(0.5f, 1f), Width = 4, Height = 256 };
        var background = new TextureRect { Texture = texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        background.MouseFilter = Control.MouseFilterEnum.Ignore;
        return background;
    }

    /// <summary>A framed ACUI window (no title bar) centred in the window, holding a vertical stack.</summary>
    public static VBoxContainer CentredPanel(Control parent, int width)
    {
        var centre = new CenterContainer();
        centre.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        parent.AddChild(centre);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(width, 0) };
        var frame = AcuiArt.Window(titleHeight: 0, side: 24, bottom: 24);
        frame.ContentMarginTop = 20;
        panel.AddThemeStyleboxOverride("panel", frame);
        centre.AddChild(panel);

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 10);
        panel.AddChild(stack);
        return stack;
    }

    /// <summary>A title in ACUI's face: Quattrocento Bold, gold, with a shadow.</summary>
    public static Label Title(string text, int size = 34)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center };
        Palette.StyleTitle(label, size);
        return label;
    }

    public static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", Palette.TextDim);
        label.AddThemeFontSizeOverride("font_size", 13);
        return label;
    }

    public static LineEdit Field(VBoxContainer stack, string caption, string value, bool secret = false)
    {
        stack.AddChild(Caption(caption));
        var field = new LineEdit { Text = value, Secret = secret, CustomMinimumSize = new Vector2(0, 34) };
        stack.AddChild(field);
        return field;
    }
}
