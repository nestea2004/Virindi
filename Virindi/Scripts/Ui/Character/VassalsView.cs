using AcClient.Core.World.Social;
using Godot;

namespace Virindi.Ui.Character;

/// <summary>
/// The character sheet's Vassals tab: everyone sworn directly to you, online first, with level,
/// allegiance rank, loyalty, leadership and the experience they have passed up to you.
/// Polls the allegiance snapshot it is given and redraws when it changes.
/// </summary>
public partial class VassalsView : VBoxContainer
{
    private static readonly Color Online = new(0.45f, 0.85f, 0.45f);
    private static readonly Color Offline = new(0.45f, 0.45f, 0.45f);
    private static readonly (string Name, int Width)[] Columns =
        { ("", 18), ("Name", 0), ("Level", 56), ("Rank", 48), ("Loyalty", 64), ("Leadership", 84), ("XP passed up", 120) };

    private readonly Label _summary;
    private readonly VBoxContainer _rows = new();
    private Allegiance? _shown;

    public VassalsView()
    {
        AddThemeConstantOverride("separation", 6);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        _summary = new Label();
        _summary.AddThemeColorOverride("font_color", Palette.TextDim);
        _summary.AddThemeFontSizeOverride("font_size", 13);
        AddChild(_summary);

        var frame = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", AcuiArt.ListBox(8));
        AddChild(frame);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 4);
        frame.AddChild(column);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        foreach (var (name, width) in Columns) header.AddChild(Cell(name, width, Palette.Gold, 12));
        column.AddChild(header);
        column.AddChild(new ColorRect { Color = Palette.PanelEdge with { A = 0.5f }, CustomMinimumSize = new Vector2(0, 1) });

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(_rows);
        column.AddChild(scroll);
    }

    public Func<Allegiance>? Allegiance { get; set; }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        var a = Allegiance?.Invoke() ?? AcClient.Core.World.Social.Allegiance.None;
        if (ReferenceEquals(a, _shown)) return;
        _shown = a;
        Show(a);
    }

    private void Show(Allegiance a)
    {
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        int online = a.Vassals.Count(v => v.Online);
        _summary.Text = a.Vassals.Count == 0
            ? "No one has sworn allegiance to you yet."
            : $"{a.Vassals.Count} vassal{(a.Vassals.Count == 1 ? "" : "s")} · {online} online · {a.Followers:N0} followers below you in all";

        foreach (var v in a.Vassals.OrderByDescending(v => v.Online).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
        {
            var row = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
            AcuiArt.HoverRow(row, 5, 3);
            row.TooltipText = $"{v.Name}: level {v.Level}, allegiance rank {v.Rank}{(v.Online ? ", online" : ", offline")}\n" +
                              $"{v.XpTithed:N0} experience passed up to you" + (v.XpCached > 0 ? $", {v.XpCached:N0} waiting" : "");
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            line.AddThemeConstantOverride("separation", 8);
            row.AddChild(line);
            line.AddChild(Cell("●", Columns[0].Width, v.Online ? Online : Offline, 11));
            line.AddChild(Cell(v.Name, 0, v.Online ? Palette.Text : Palette.TextDim, 14));
            line.AddChild(Cell(v.Level > 0 ? v.Level.ToString() : "", Columns[2].Width, Palette.Text, 13));
            line.AddChild(Cell(v.Rank.ToString(), Columns[3].Width, Palette.Text, 13));
            line.AddChild(Cell(v.Loyalty.ToString(), Columns[4].Width, Palette.Text, 13));
            line.AddChild(Cell(v.Leadership.ToString(), Columns[5].Width, Palette.Text, 13));
            line.AddChild(Cell(v.XpTithed.ToString("N0"), Columns[6].Width, new Color(0.70f, 0.55f, 1f), 13));
            _rows.AddChild(row);
        }
    }

    private static Label Cell(string text, int width, Color colour, int size)
    {
        var label = new Label
        {
            Text = text,
            CustomMinimumSize = new Vector2(width, 0),
            HorizontalAlignment = width == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        if (width == 0) label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }
}
