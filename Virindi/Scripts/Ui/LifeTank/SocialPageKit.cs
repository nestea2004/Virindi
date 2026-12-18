using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>Rows shared by the Fellowship, Options, Profiles and Log pages (labelled fields, numbers, scrolling columns).</summary>
internal static class SocialPageKit
{
    /// <summary>A scrolling column filling <paramref name="content"/>.</summary>
    public static VBoxContainer Column(Control content, int separation = 8)
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", separation);
        scroll.AddChild(column);
        return column;
    }

    public static HBoxContainer Row(int separation = 12)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", separation);
        return row;
    }

    /// <summary>"Label [field]": the edit is kept when the field loses focus or Enter is pressed.</summary>
    public static HBoxContainer Field(string label, string value, Action<string> changed, float width = 260, string placeholder = "")
    {
        var row = Row();
        row.AddChild(Label(label));
        var field = MenuKit.Field(placeholder, width);
        field.Text = value;
        field.TextSubmitted += t => changed(t);
        field.FocusExited += () => changed(field.Text);
        row.AddChild(field);
        return row;
    }

    /// <summary>"Label [number]".</summary>
    public static HBoxContainer Number(string label, double value, double min, double max, double step, Action<double> changed, string suffix = "")
    {
        var row = Row();
        row.AddChild(Label(label));
        var spin = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = value, Suffix = suffix, CustomMinimumSize = new Vector2(120, MenuKit.ButtonHeight) };
        spin.ValueChanged += v => changed(v);
        row.AddChild(spin);
        return row;
    }

    /// <summary>A check box with a number beside it ("Stop below [50] Prismatic Tapers").</summary>
    public static HBoxContainer CheckNumber(string label, bool on, Action<bool> toggled, double value, double min, double max, Action<double> changed, string after = "")
    {
        var row = Row();
        row.AddChild(MenuKit.Check(label, on, toggled));
        var spin = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Value = value, CustomMinimumSize = new Vector2(110, MenuKit.ButtonHeight) };
        spin.ValueChanged += v => changed(v);
        row.AddChild(spin);
        if (after != "") row.AddChild(MenuKit.Text(after, MenuKit.Muted));
        return row;
    }

    public static Label Label(string text) => MenuKit.Text(text, MenuKit.Ink);
}
