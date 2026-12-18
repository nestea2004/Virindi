using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// One item tooltip drawn from an <see cref="ItemTooltip"/> as AC++'s hover card
/// (layouts/windows/hover_card/item.json): the icon on its plate, the name bold 17 (gold; Virindi
/// keeps its quality colour for better than common items), the item's kind in a muted line under
/// it; then each group of lines between rules, 23 apart (labels 15, values bold 15), binding words
/// and the set as tag plates, spells in blue, requirements green when met and red when not, the
/// item's own words as text, and Value and Burden at the foot. Optionally headed "Currently
/// equipped" for the comparison beside the main one. An empty slot gets the plain titled tooltip.
/// </summary>
public partial class ItemTooltipView : PanelContainer
{
    public const int MaxWidth = (int)HoverCard.Width;

    public static readonly Color Uncommon = new(0.36f, 0.86f, 0.36f);
    public static readonly Color Rare = new(0.36f, 0.62f, 1f);
    public static readonly Color Epic = new(0.74f, 0.45f, 0.98f);
    public static readonly Color Legendary = new(1f, 0.56f, 0.16f);
    public static readonly Color SpellColour = HoverCard.SpellBlue;
    public static readonly Color Bonus = HoverCard.Green;
    public static readonly Color Unmet = HoverCard.Red;
    public static readonly Color Flavor = HoverCard.Ink;

    private readonly VBoxContainer _rows;

    public ItemTooltipView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _rows = HoverCard.Stack(0);
        AddChild(_rows);
        AddThemeStyleboxOverride("panel", HoverCard.Box());
    }

    /// <summary>The colour a quality's names are drawn in.</summary>
    public static Color QualityColour(ItemQuality q) => q switch
    {
        ItemQuality.Uncommon => Uncommon, ItemQuality.Rare => Rare, ItemQuality.Epic => Epic,
        ItemQuality.Legendary => Legendary, _ => Palette.Text,
    };

    public static Color StyleColour(TooltipStyle s) => s switch
    {
        TooltipStyle.Dim => HoverCard.Muted, TooltipStyle.Bonus => Bonus, TooltipStyle.Unmet => Unmet,
        TooltipStyle.Spell => SpellColour, TooltipStyle.Set => HoverCard.Gold, TooltipStyle.Flavor => Flavor,
        _ => HoverCard.Ink,
    };

    /// <summary>Shows an item's tooltip; <paramref name="header"/> ("Currently equipped") goes above the name.</summary>
    public void Show(ItemTooltip tip, string header = "", bool waiting = false, Texture2D? icon = null)
    {
        Clear();
        AddThemeStyleboxOverride("panel", HoverCard.Box());
        _rows.CustomMinimumSize = new Vector2(HoverCard.Inner, 0);
        if (header != "")
        {
            _rows.AddChild(HoverCard.Line(header, HoverCard.Muted, 14));
            _rows.AddChild(HoverCard.Gap(4));
        }

        // The head: binding words lead the lines, then the kind line (where it goes, what it is).
        var lines = tip.Lines.ToList();
        var tags = new List<string>();
        int i = 0;
        for (; i < lines.Count && lines[i].Style == TooltipStyle.Binding; i++) tags.Add(lines[i].Left);
        string kind = "";
        if (i < lines.Count && lines[i].Style == TooltipStyle.Stat && !lines[i].Left.StartsWith("Requires"))
        {
            kind = lines[i].Right == "" ? lines[i].Left : lines[i].Left == "" ? lines[i].Right : $"{lines[i].Left} · {lines[i].Right}";
            i++;
        }
        var nameColour = tip.Quality == ItemQuality.Common ? HoverCard.Gold : QualityColour(tip.Quality);
        _rows.AddChild(HoverCard.Head(icon, tip.Name, nameColour, kind));

        // The rest in groups: a rule before each, rows 23 apart; Value and Burden as the foot.
        var groups = new List<List<TooltipLine>> { new() };
        if (tags.Count > 0) groups[0].AddRange(tags.Select(t => new TooltipLine(t, "", TooltipStyle.Binding)));
        for (; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Style == TooltipStyle.Spacer) { groups.Add(new()); continue; }
            bool foot = IsFoot(line);
            bool tag = line.Style is TooltipStyle.Binding or TooltipStyle.Set;
            var last = groups[^1];
            // The item's own words, the foot and the tags each get their own group.
            if (last.Count > 0 && (foot || IsFoot(last[^1]) || (line.Style == TooltipStyle.Flavor) != (last[^1].Style == TooltipStyle.Flavor) || tag != IsTag(last[^1])))
                groups.Add(last = new());
            last.Add(line);
        }
        foreach (var group in groups.Where(g => g.Count > 0))
        {
            _rows.AddChild(HoverCard.Rule(above: 9, below: 9));
            AddGroup(group);
        }
        if (waiting && !tip.Appraised)
        {
            _rows.AddChild(HoverCard.Gap(HoverCard.RowGap));
            _rows.AddChild(HoverCard.Line("Appraising…", HoverCard.Muted, 14));
        }
        Visible = true;
        ResetSize();
    }

    /// <summary>A plain one- or two-line tooltip (an empty equipment slot, say): the titled tooltip.</summary>
    public void ShowText(string title, string note = "")
    {
        Clear();
        AddThemeStyleboxOverride("panel", HoverCard.TooltipBox());
        _rows.CustomMinimumSize = Vector2.Zero;
        _rows.AddChild(HoverCard.TooltipText(title, title: true));
        if (note != "") _rows.AddChild(HoverCard.TooltipText(note));
        Visible = true;
        ResetSize();
    }

    private static bool IsTag(TooltipLine line) => line.Style is TooltipStyle.Binding or TooltipStyle.Set;

    private static bool IsFoot(TooltipLine line) =>
        line.Style == TooltipStyle.Dim && (line.Left.StartsWith("Value ") || line.Right.StartsWith("Burden "));

    private void AddGroup(List<TooltipLine> group)
    {
        if (group.All(IsTag))
        {
            _rows.AddChild(HoverCard.Tags(group.Select(l => l.Left)));
            return;
        }
        for (int i = 0; i < group.Count; i++)
        {
            if (i > 0) _rows.AddChild(HoverCard.Gap(group[i].Style == TooltipStyle.Flavor ? 8 : HoverCard.RowGap));
            _rows.AddChild(Line(group[i]));
        }
    }

    private void Clear()
    {
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
    }

    private static Control Line(TooltipLine line)
    {
        if (IsFoot(line))
        {
            // "Value 1,800" and "Burden 650": muted labels, bold numbers.
            var foot = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, HoverCard.RowHeight) };
            foot.AddThemeConstantOverride("separation", 6);
            AddPair(foot, line.Left);
            foot.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            AddPair(foot, line.Right);
            return foot;
        }
        if (line.Style == TooltipStyle.Flavor || (line.Right == "" && line.Left.Length > 40))
            return HoverCard.Paragraph(line.Left, line.Style == TooltipStyle.Flavor ? HoverCard.Ink : Colour(line));
        if (line.Style == TooltipStyle.Spell)
            return HoverCard.Line(line.Left, HoverCard.SpellBlue, 15, right: line.Right);
        if (IsTag(line)) return HoverCard.Tags(new[] { line.Left });
        if (line.Right == "") return HoverCard.Line(line.Left, Colour(line));
        // A label and its value: muted label, bold value (green or red when the line is).
        var colour = Colour(line);
        return HoverCard.Row(line.Left, line.Right, line.Style is TooltipStyle.Dim or TooltipStyle.Stat ? HoverCard.Ink : colour,
            labelColour: line.Style is TooltipStyle.Dim or TooltipStyle.Stat ? HoverCard.Muted : colour);
    }

    /// <summary>A line's colour; a requirement that is met is green.</summary>
    private static Color Colour(TooltipLine line) =>
        line.Style == TooltipStyle.Stat && line.Left.StartsWith("Requires ") ? HoverCard.Green : StyleColour(line.Style);

    private static void AddPair(HBoxContainer row, string text)
    {
        if (text == "") return;
        int space = text.IndexOf(' ');
        string label = space < 0 ? text : text[..space], value = space < 0 ? "" : text[(space + 1)..];
        row.AddChild(HoverCard.Text(label, 15, HoverCard.Muted, box: HoverCard.RowHeight));
        if (value != "") row.AddChild(HoverCard.Text(value, 15, HoverCard.Ink, bold: true, box: HoverCard.RowHeight));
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
        _main.Show(_context.TooltipFor(item), waiting: asking, icon: _context.Icons?.For(item));
        for (int i = 0; i < compare.Count && i < _compare.Length; i++)
            _compare[i].Show(_context.TooltipFor(compare[i]), "Currently equipped", asking, _context.Icons?.For(compare[i]));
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
