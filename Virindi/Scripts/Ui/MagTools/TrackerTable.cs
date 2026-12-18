using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// A dark scrolling table for the trackers' pages: a gold header row and rows of text in fixed
/// columns (the first column takes the spare width). Rows are rebuilt only when the text changed.
/// </summary>
public sealed partial class TrackerTable : VBoxContainer
{
    private readonly (string Title, float Width, bool Right)[] _columns;
    private readonly VBoxContainer _rows;
    private string _shown = "";

    public TrackerTable(float height, params (string Title, float Width, bool Right)[] columns)
    {
        _columns = columns;
        AddThemeConstantOverride("separation", 2);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(Line(columns.Select(c => c.Title).ToArray(), MenuKit.TableHead));
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.CustomMinimumSize = new Vector2(0, height);
        box.SizeFlagsVertical = height <= 0 ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin;
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 1);
        var pad = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) pad.AddThemeConstantOverride(side, 4);
        pad.AddChild(_rows);
        scroll.AddChild(pad);
        AddChild(box);
    }

    /// <summary>Shows <paramref name="rows"/> (one string per column; a null colour is the usual ink).</summary>
    public void Set(IEnumerable<(string[] Cells, Color? Colour)> rows, string empty = "Nothing yet.")
    {
        var list = rows.ToList();
        string key = string.Join("\n", list.Select(r => string.Join("\t", r.Cells) + r.Colour));
        if (key == _shown && _rows.GetChildCount() > 0) return;
        _shown = key;
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        if (list.Count == 0) { _rows.AddChild(MenuKit.Text(empty, MenuKit.Muted)); return; }
        foreach (var (cells, colour) in list) _rows.AddChild(Line(cells, colour ?? MenuKit.Ink));
    }

    private HBoxContainer Line(string[] cells, Color colour)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 8);
        for (int i = 0; i < _columns.Length; i++)
        {
            var (_, width, right) = _columns[i];
            var label = MenuKit.Text(i < cells.Length ? cells[i] : "", colour);
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            label.CustomMinimumSize = new Vector2(width, 0);
            if (i == 0) label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
        }
        return row;
    }

    /// <summary>"12s", "5m", "3h 10m", "2d": how long ago or how long left.</summary>
    public static string Span(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds}s";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes}m";
        if (t.TotalDays < 1) return t.Minutes == 0 ? $"{(int)t.TotalHours}h" : $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{(int)t.TotalDays}d";
    }
}
