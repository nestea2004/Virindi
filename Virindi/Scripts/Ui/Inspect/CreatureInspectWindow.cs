using AcClient.Core.World.Appraisal;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inspect;

/// <summary>
/// The inspect card for people and creatures: name and "Level 87 Sho", health, then for players
/// their allegiance (name, monarch, patron, rank) and fellowship, and what else they share
/// (title, PK status, time played); for NPCs and monsters their description. Attributes show
/// when the appraisal succeeded. Drag by the header.
/// </summary>
public partial class CreatureInspectWindow : PanelContainer
{
    private static readonly Color Rule = new(0.56f, 0.44f, 0.26f, 0.45f);
    private const int Width = 340;

    private readonly Label _name, _subtitle;
    private readonly VBoxContainer _body = new();
    private bool _dragging;

    public uint Shown { get; private set; }

    public CreatureInspectWindow()
    {
        Theme = Palette.CreateTheme();
        MouseFilter = MouseFilterEnum.Stop;
        // ACUI's framed window; its title bar is as tall as this window's header (icon, name, what it is).
        var window = AcuiArt.Window(titleHeight: 50, side: 14, bottom: 14);
        window.ContentMarginTop = 8;
        AddThemeStyleboxOverride("panel", window);

        var root = new VBoxContainer { CustomMinimumSize = new Vector2(Width, 0) };
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);

        var header = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Move };
        header.GuiInput += OnDragInput;
        root.AddChild(header);
        var names = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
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

        _body.AddThemeConstantOverride("separation", 10);
        root.AddChild(_body);
    }

    /// <summary>Shows a creature or player appraisal. <paramref name="titleName"/> names character titles.</summary>
    public void Show(ItemAppraisal a, string name, bool player, Func<uint, string>? titleName = null)
    {
        Shown = a.Guid;
        _name.Text = name;
        _name.AddThemeColorOverride("font_color", player ? new Color(0.55f, 0.80f, 1f) : Palette.Gold);
        string subtitle = CreatureSheet.Subtitle(a, player);
        _subtitle.Text = a.Success ? subtitle : (subtitle == "" ? "" : subtitle + "  ·  ") + "appraisal failed, details hidden";
        Clear(_body);

        if (a.Creature is { MaxHealth: > 0 } c)
        {
            var health = new StatusBar(Palette.Health, 18);
            health.SetValue(c.Health / (float)c.MaxHealth, $"{c.Health} / {c.MaxHealth}");
            health.TooltipText = "Health";
            _body.AddChild(health);
        }

        if (player)
        {
            var allegiance = Section("Allegiance");
            foreach (var (label, value) in CreatureSheet.Allegiance(a, name))
                allegiance.AddChild(Row(label == "Allegiance" ? "Name" : label, value, value is "None" ? Palette.TextDim : Palette.Text));
            var fellowship = Section("Fellowship");
            string fellow = CreatureSheet.Fellowship(a);
            fellowship.AddChild(Row("Name", fellow, a.String(CreatureSheet.Ids.Fellowship) is null ? Palette.TextDim : Palette.Text));
            var details = CreatureSheet.Details(a, titleName);
            if (details.Count > 0)
            {
                var section = Section("Details");
                foreach (var (label, value) in details) section.AddChild(Row(label, value, Palette.Text));
            }
        }
        else if (CreatureSheet.Description(a) is { } description)
        {
            var section = Section("");
            var text = Text(description, 13, Palette.Text);
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.CustomMinimumSize = new Vector2(Width, 0);
            section.AddChild(text);
        }

        if (a.Creature?.Attributes is { Length: >= 10 } at)
        {
            var section = Section("Attributes");
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 24);
            grid.AddThemeConstantOverride("v_separation", 3);
            for (int i = 0; i < 6; i++) grid.AddChild(Row(CreatureSheet.AttributeNames[i], at[i].ToString(), Palette.Text, 150));
            grid.AddChild(Row("Stamina", $"{at[6]} / {at[8]}", Palette.Stamina.Lightened(0.3f), 150));
            grid.AddChild(Row("Mana", $"{at[7]} / {at[9]}", Palette.Mana.Lightened(0.45f), 150));
            section.AddChild(grid);
        }

        Visible = true;
        ResetSize();
        Callable.From(ResetSize).CallDeferred();
    }

    private VBoxContainer Section(string heading)
    {
        if (_body.GetChildCount() > 0) _body.AddChild(Line());
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 3);
        if (heading != "") section.AddChild(Text(heading, 13, Palette.Gold));
        _body.AddChild(section);
        return section;
    }

    private static Control Row(string label, string value, Color valueColour, int width = 0)
    {
        var row = new HBoxContainer();
        if (width > 0) row.CustomMinimumSize = new Vector2(width, 0);
        row.AddThemeConstantOverride("separation", 12);
        var l = Text(label, 13, Palette.TextDim);
        l.CustomMinimumSize = new Vector2(width > 0 ? 0 : 78, 0);
        if (width > 0) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(l);
        var v = Text(value, 13, valueColour);
        if (width == 0) { v.SizeFlagsHorizontal = SizeFlags.ExpandFill; v.AutowrapMode = TextServer.AutowrapMode.WordSmart; }
        row.AddChild(v);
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
        else if (e is InputEventMouseMotion m && _dragging)
        {
            var parent = GetParentAreaSize();
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
        }
    }
}
