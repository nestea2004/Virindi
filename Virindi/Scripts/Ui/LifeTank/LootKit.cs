using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>Small form controls the Loot and Salvage pages share: labelled numbers, names and choices.</summary>
internal static class LootKit
{
    public const float LabelWidth = 150;

    public static VBoxContainer Column(int separation = 6)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", separation);
        return column;
    }

    public static HBoxContainer Row(int separation = 10)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", separation);
        return row;
    }

    public static Control Labelled(string label, Control control, float labelWidth = LabelWidth)
    {
        var row = Row();
        var text = MenuKit.Text(label, MenuKit.Ink);
        text.CustomMinimumSize = new Vector2(labelWidth, 0);
        row.AddChild(text);
        row.AddChild(control);
        return row;
    }

    public static SpinBox Spin(double value, double min, double max, Action<int> changed, float width = 96, double step = 1)
    {
        var spin = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = value, CustomMinimumSize = new Vector2(width, 28), Rounded = step >= 1 };
        spin.ValueChanged += v => changed((int)Math.Round(v));
        return spin;
    }

    public static Control Number(string label, double value, double min, double max, Action<int> changed, float labelWidth = LabelWidth) =>
        Labelled(label, Spin(value, min, max, changed), labelWidth);

    public static LineEdit Name(string text, string placeholder, Action<string> changed, float width = 200)
    {
        var field = MenuKit.Field(placeholder, width);
        field.Text = text;
        field.TextChanged += t => changed(t.Trim());
        return field;
    }

    public static OptionButton Choice(IEnumerable<string> items, int selected, Action<int> chosen, float width = 180)
    {
        var pick = new OptionButton { CustomMinimumSize = new Vector2(width, 28), FocusMode = Control.FocusModeEnum.None };
        foreach (var item in items) pick.AddItem(item);
        pick.Selected = Math.Clamp(selected, -1, pick.ItemCount - 1);
        pick.ItemSelected += i => chosen((int)i);
        return pick;
    }

    /// <summary>A check box indented under another (LifeTank's sub-options).</summary>
    public static Control Indented(Control control, float by = 24)
    {
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", (int)by);
        margin.AddChild(control);
        return margin;
    }

    /// <summary>A dark scrolling list of <paramref name="height"/>, returning the box and the column its rows go in.</summary>
    public static (Control Box, VBoxContainer Rows) List(float height)
    {
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.CustomMinimumSize = new Vector2(0, height);
        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        var pad = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) pad.AddThemeConstantOverride(side, 4);
        pad.AddChild(rows);
        scroll.AddChild(pad);
        return (box, rows);
    }

    public static void Clear(Node node)
    {
        foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); }
    }
}
