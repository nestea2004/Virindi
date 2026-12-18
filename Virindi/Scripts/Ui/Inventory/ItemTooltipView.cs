using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// One item tooltip drawn from an <see cref="ItemTooltip"/>: the name in its quality colour (the
/// frame edge too), then each line, left text and right text, coloured by its style. Optionally
/// headed "Currently equipped" for the comparison beside the main one.
/// </summary>
public partial class ItemTooltipView : PanelContainer
{
    public const int MaxWidth = 300;

    public static readonly Color Uncommon = new(0.36f, 0.86f, 0.36f);
    public static readonly Color Rare = new(0.36f, 0.62f, 1f);
    public static readonly Color Epic = new(0.74f, 0.45f, 0.98f);
    public static readonly Color Legendary = new(1f, 0.56f, 0.16f);
    public static readonly Color SpellColour = new(0.70f, 0.56f, 1f);
    public static readonly Color Bonus = new(0.40f, 0.90f, 0.40f);
    public static readonly Color Unmet = new(0.98f, 0.32f, 0.28f);
    public static readonly Color Flavor = new(0.95f, 0.80f, 0.42f);

    private readonly VBoxContainer _rows;

    public ItemTooltipView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _rows.AddThemeConstantOverride("separation", 1);
        AddChild(_rows);
        Edge(Palette.PanelEdge);
    }

    /// <summary>The colour a quality's names are drawn in.</summary>
    public static Color QualityColour(ItemQuality q) => q switch
    {
        ItemQuality.Uncommon => Uncommon, ItemQuality.Rare => Rare, ItemQuality.Epic => Epic,
        ItemQuality.Legendary => Legendary, _ => Palette.Text,
    };

    public static Color StyleColour(TooltipStyle s) => s switch
    {
        TooltipStyle.Dim => Palette.TextDim, TooltipStyle.Bonus => Bonus, TooltipStyle.Unmet => Unmet,
        TooltipStyle.Spell => SpellColour, TooltipStyle.Set => Palette.Gold, TooltipStyle.Flavor => Flavor,
        _ => Palette.Text,
    };

    /// <summary>Shows an item's tooltip; <paramref name="header"/> ("Currently equipped") goes above the name.</summary>
    public void Show(ItemTooltip tip, string header = "", bool waiting = false)
    {
        Clear();
        if (header != "") _rows.AddChild(Text(header, 11, Palette.TextDim));
        var colour = QualityColour(tip.Quality);
        Edge(tip.Quality == ItemQuality.Common ? Palette.PanelEdge : colour.Darkened(0.25f));
        var name = Text(tip.Name, 16, colour);
        _rows.AddChild(name);
        foreach (var line in tip.Lines) _rows.AddChild(Line(line));
        if (waiting && !tip.Appraised) _rows.AddChild(Text("Appraising…", 11, Palette.TextDim));
        Visible = true;
        ResetSize();
    }

    /// <summary>A plain one- or two-line tooltip (an empty equipment slot, say).</summary>
    public void ShowText(string title, string note = "")
    {
        Clear();
        Edge(Palette.PanelEdge);
        _rows.AddChild(Text(title, 14, Palette.Text));
        if (note != "") _rows.AddChild(Text(note, 12, Palette.TextDim));
        Visible = true;
        ResetSize();
    }

    private void Edge(Color edge)
    {
        // ACUI's tooltip bevel; the WoW-style quality colour is the thin line inside it.
        AddThemeStyleboxOverride("panel", AcuiArt.TooltipCard(edge == Palette.PanelEdge ? null : edge));
    }

    private void Clear()
    {
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
    }

    private static Control Line(TooltipLine line)
    {
        var colour = StyleColour(line.Style);
        if (line.Right == "")
        {
            var only = Text(line.Left, 13, colour);
            if (line.Left.Length > 40)
            {
                only.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                only.CustomMinimumSize = new Vector2(MaxWidth - 16, 0);
            }
            return only;
        }
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 18);
        var left = Text(line.Left, 13, colour);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(left);
        // Right-hand text on a coloured line (a spell's "cast on use") is dimmer, like WoW's.
        row.AddChild(Text(line.Right, 13, line.Style is TooltipStyle.Stat or TooltipStyle.Dim ? colour : Palette.TextDim));
        return row;
    }

    private static Label Text(string text, int size, Color colour)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 3);
        return label;
    }
}

/// <summary>
/// Shows the tooltip of whatever item slot the mouse is over, at once (no hover delay), beside
/// the slot; with a "Currently equipped" card next to it when the item would replace something
/// worn. Polls each frame, so it fills in when the appraisal arrives and follows stack changes.
/// Hidden while dragging. Lives on its own canvas layer above every window.
/// </summary>
public partial class ItemTooltipHost : CanvasLayer
{
    private const float Gap = 6;

    private readonly InventoryContext _context;
    private readonly ItemTooltipView _main = new() { Visible = false };
    private readonly ItemTooltipView[] _compare = { new() { Visible = false }, new() { Visible = false } };
    private string _shown = "";

    public ItemTooltipHost(InventoryContext context)
    {
        _context = context;
        Layer = 20;
        Name = "ItemTooltips";
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        root.AddChild(_main);
        foreach (var c in _compare) root.AddChild(c);
    }

    public override void _Process(double delta)
    {
        var slot = _context.Hovered;
        if (slot is null || !GodotObject.IsInstanceValid(slot) || !slot.IsVisibleInTree() || GetViewport().GuiIsDragging())
        {
            HideAll();
            return;
        }

        var item = slot.Item;
        var compare = item is null ? new List<WorldObject>() : _context.EquippedInstead(item);
        string signature = Signature(slot, item, compare);
        if (signature != _shown)
        {
            _shown = signature;
            Build(slot, item, compare);
        }
        Place(slot);
    }

    private void HideAll()
    {
        if (_shown == "" && !_main.Visible) return;
        _shown = "";
        _main.Visible = false;
        foreach (var c in _compare) c.Visible = false;
    }

    /// <summary>What the tooltip shows, so it is rebuilt only when that changes.</summary>
    private string Signature(ItemSlot slot, WorldObject? item, List<WorldObject> compare)
    {
        if (item is null) return $"empty:{slot.GetInstanceId()}";
        string Part(WorldObject o) =>
            $"{o.Guid}:{o.Name}:{o.Details.StackSize}:{o.Details.Structure}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_context.Appraisal?.Invoke(o.Guid) ?? (object)0)}";
        return string.Join("|", new[] { item }.Concat(compare).Select(Part));
    }

    private void Build(ItemSlot slot, WorldObject? item, List<WorldObject> compare)
    {
        foreach (var c in _compare) c.Visible = false;
        if (item is null)
        {
            // Empty equipment slots say what goes there; empty pack slots say nothing.
            if (slot.Target.Slot != AcClient.Core.World.Inventory.EquipMask.None && slot.Caption != "")
                _main.ShowText(SlotTitle(slot.Caption), "Empty: drag an item here to wear it");
            else if (slot.Target.PackSlot)
                _main.ShowText("Side pack slot", "Empty: drag a pack or focus here");
            else _main.Visible = false;
            return;
        }
        bool asking = _context.RequestAppraisal is not null;
        _main.Show(_context.TooltipFor(item), waiting: asking);
        for (int i = 0; i < compare.Count && i < _compare.Length; i++)
            _compare[i].Show(_context.TooltipFor(compare[i]), "Currently equipped", asking);
    }

    private static string SlotTitle(string caption) => caption.Replace('\n', ' ') switch
    {
        "L wrist" => "Left wrist", "R wrist" => "Right wrist", "L ring" => "Left ring", "R ring" => "Right ring",
        "Blue" => "Blue aetheria", "Yellow" => "Yellow aetheria", "Red" => "Red aetheria", var other => other,
    };

    /// <summary>Beside the slot (right, else left), the comparisons beside that, all kept on screen.</summary>
    private void Place(ItemSlot slot)
    {
        if (!_main.Visible) return;
        var view = GetViewport().GetVisibleRect().Size;
        var xf = slot.GetGlobalTransformWithCanvas();
        var anchor = new Rect2(xf.Origin, slot.Size * xf.Scale);

        var size = _main.GetCombinedMinimumSize();
        _main.Size = size;
        var shown = _compare.Where(c => c.Visible).ToList();
        float compareWidth = shown.Sum(c => c.GetCombinedMinimumSize().X + Gap);

        bool right = anchor.End.X + Gap + size.X + compareWidth <= view.X || anchor.Position.X - Gap - size.X - compareWidth < 0;
        float x = right ? anchor.End.X + Gap : anchor.Position.X - Gap - size.X;
        float y = Mathf.Clamp(anchor.Position.Y, 0, Math.Max(0, view.Y - size.Y));
        x = Mathf.Clamp(x, 0, Math.Max(0, view.X - size.X));
        _main.Position = new Vector2(x, y);

        float next = right ? x + size.X + Gap : x - Gap;
        foreach (var c in shown)
        {
            var cs = c.GetCombinedMinimumSize();
            c.Size = cs;
            float cx = right ? next : next - cs.X;
            c.Position = new Vector2(Mathf.Clamp(cx, 0, Math.Max(0, view.X - cs.X)), Mathf.Clamp(y, 0, Math.Max(0, view.Y - cs.Y)));
            next = right ? cx + cs.X + Gap : cx - Gap;
        }
    }
}
