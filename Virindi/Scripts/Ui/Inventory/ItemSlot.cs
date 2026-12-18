using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>Where a dragged item was let go: a container slot, an equipment slot, or the world.</summary>
/// <param name="PackSlot">A side-pack slot: only packs and foci may go there.</param>
/// <param name="SideSlot">The side-pack slot this square shows (0-6), or -1: a pack or focus dropped here moves to that slot.</param>
public readonly record struct DropTarget(uint Container = 0, int Placement = 0, EquipMask Slot = EquipMask.None, bool World = false, bool PackSlot = false, int SideSlot = -1);

/// <summary>
/// One square of an item grid, side-pack column or paperdoll: draws the item's composed icon
/// and stack count, shows its tooltip on hover (through <see cref="ItemTooltipHost"/>), and is
/// both a drag source and a drop target. While an item is dragged, equipment slots it can go in
/// light up and the slot it came from fades.
/// Double-click activates the item (use, wield, unwield or open); right-click inspects it (the
/// inspect window plus a summary in chat; with Shift, the chat line only).
/// </summary>
public partial class ItemSlot : Control
{
    public const int DefaultSize = 40;

    private readonly InventoryContext _context;
    private readonly Label _count;
    private readonly Label _caption;
    private Texture2D? _icon;
    private bool _hover;
    private bool _dropHover;
    private DragHint _drag;

    private enum DragHint { None, Source, Accepts }

    public ItemSlot(InventoryContext context, DropTarget target, int size = DefaultSize, string caption = "")
    {
        _context = context;
        Target = target;
        CustomMinimumSize = new Vector2(size, size);
        MouseFilter = MouseFilterEnum.Stop;
        TextureFilter = TextureFilterEnum.Nearest; // icons are pixel art

        _caption = new Label
        {
            Text = caption,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _caption.AddThemeFontSizeOverride("font_size", 9);
        _caption.AddThemeColorOverride("font_color", CaptionColour);
        _caption.AddThemeConstantOverride("outline_size", 0);
        _caption.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_caption);

        _count = new Label { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, MouseFilter = MouseFilterEnum.Ignore };
        _count.AddThemeFontSizeOverride("font_size", 12);
        _count.AddThemeColorOverride("font_color", HudArt.Ink);
        _count.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
        _count.AddThemeConstantOverride("outline_size", 4);
        _count.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _count.OffsetRight = -3;
        _count.OffsetBottom = -1;
        AddChild(_count);

        MouseEntered += () => { _hover = true; _context.Hover(this); QueueRedraw(); };
        MouseExited += () => { _hover = false; _dropHover = false; _context.Unhover(this); QueueRedraw(); };
        // The held look follows the left button; the signal comes before any subclass's input handling.
        GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left }) QueueRedraw(); };
    }

    /// <summary>The ACUI slot piece's kind: equipment slots have their own, else filled or empty.</summary>
    private HudArt.SlotKind Kind => Target.Slot != EquipMask.None ? HudArt.SlotKind.Equip
        : Item is not null || _placeholder is not null ? HudArt.SlotKind.Filled : HudArt.SlotKind.Empty;

    /// <summary>The placeholder shown while empty ("Head", "L ring", "Pack").</summary>
    public string Caption => _caption.Text;

    /// <summary>A picture drawn while the slot is empty, in place of its caption (the main pack's backpack).</summary>
    public Texture2D? Placeholder
    {
        get => _placeholder;
        set { _placeholder = value; _caption.Visible = Item is null && value is null; QueueRedraw(); }
    }
    private Texture2D? _placeholder;

    /// <summary>What dropping here means.</summary>
    public DropTarget Target { get; set; }

    /// <summary>The item shown, or null for an empty slot.</summary>
    public WorldObject? Item { get; private set; }

    /// <summary>Highlighted (the open side pack, for instance).</summary>
    public bool Selected
    {
        get => _selected;
        set { _selected = value; QueueRedraw(); }
    }
    private bool _selected;

    public void SetItem(WorldObject? item)
    {
        Item = item;
        _icon = item is null ? null : _context.Icons?.For(item);
        _caption.Visible = item is null && _placeholder is null;
        int? stack = item?.Details.StackSize;
        _count.Text = stack is > 1 ? CountText(stack.Value) : "";
        // The rich tooltip comes from ItemTooltipHost; no plain one on top of it.
        TooltipText = "";
        QueueRedraw();
    }

    /// <summary>A stack count that fits the corner of a slot: 500, 9999, 25k, 1.2m.</summary>
    public static string CountText(int n) => n switch
    {
        >= 1_000_000 => $"{n / 1_000_000.0:0.#}m".Replace(".0m", "m"),
        >= 10_000 => $"{n / 1000}k",
        _ => n.ToString(),
    };

    /// <summary>A plain-text summary: name, then value, burden, stack and where it can be worn (the bag bar's tooltips).</summary>
    public static string Describe(WorldObject item)
    {
        var d = item.Details;
        var lines = new List<string> { d.StackSize is > 1 && d.PluralName is { Length: > 0 } plural ? $"{d.StackSize} {plural}" : item.Name };
        if (d.Value is int value) lines.Add($"Value: {value:N0}");
        if (d.Burden is int burden) lines.Add($"Burden: {burden:N0}");
        if (d.MaxStackSize is > 1) lines.Add($"Stack: {d.StackSize ?? 1} / {d.MaxStackSize}");
        if (d.MaxStructure is > 0) lines.Add($"Uses: {d.Structure ?? 0} / {d.MaxStructure}");
        if (d.Workmanship is float work and > 0) lines.Add($"Workmanship: {work:0.#}");
        if (d.ValidLocations != EquipMask.None)
            lines.Add("Slot: " + string.Join(", ", EquipSlots.Split(d.ValidLocations).Select(EquipSlots.Name).Take(4)));
        if (d.ItemsCapacity is int capacity and > 0 && item.Type.HasFlag(ItemType.Container)) lines.Add($"Holds {capacity} items");
        return string.Join("\n", lines);
    }

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size);
        // The ACUI slot: slot_drop where a dragged item can go, slot_selected, else ready / hover / held.
        bool held = _hover && Input.IsMouseButtonPressed(MouseButton.Left) && _drag == DragHint.None;
        var look = HudArt.LookOf(_drag == DragHint.Accepts || _dropHover, _selected, _hover, held);
        HudArt.DrawSlot(this, rect, Kind, look);
        if (_icon is not null)
        {
            // Whole-number scaling only (32 px icons: 1x in a 40 px slot, 2x in a 70 px one), pixel-sharp.
            // Whole-number scaling when it fits (sharp), else resampled once to fit (the 30 px quick bar).
            HudArt.DrawIcon(this, _icon, rect, _drag == DragHint.Source ? new Color(1, 1, 1, 0.3f) : Colors.White);
        }
        else if (Item is null && Placeholder is not null)
        {
            // An empty slot with a picture of its own (the main pack).
            HudArt.DrawIcon(this, Placeholder, rect);
        }
        else if (Item is not null)
        {
            // No icon in the dats: the item's initial on a plain tile.
            DrawString(ThemeDB.FallbackFont, new Vector2(Size.X / 2 - 5, Size.Y / 2 + 6), Item.Name.Length > 0 ? Item.Name[..1] : "?",
                HorizontalAlignment.Left, -1, 16, HudArt.Gold);
        }
    }

    /// <summary>The largest whole-number multiple of the icon's size that fits inside the slot's border, centred.</summary>
    public static Rect2 IconRect(Vector2 slot, Vector2 icon)
    {
        if (icon.X <= 0 || icon.Y <= 0) return new Rect2(Vector2.Zero, slot);
        float room = Math.Min(slot.X, slot.Y) - 4;
        float scale = room >= icon.X ? Mathf.Floor(room / icon.X) : room / icon.X;
        var drawn = icon * scale;
        return new Rect2(((slot - drawn) / 2).Floor(), drawn);
    }

    /// <summary>The placeholder caption's colour on the dark slot.</summary>
    private static readonly Color CaptionColour = HudArt.InkMuted with { A = 0.85f };

    /// <summary>The edge of a slot the dragged item can be dropped in.</summary>
    public static readonly Color DropEdge = new(0.55f, 0.95f, 0.35f);

    public override void _Notification(int what)
    {
        if (what == NotificationDragBegin)
        {
            var hint = DragHint.None;
            if (InventoryContext.ReadDrag(GetViewport().GuiGetDragData()) is { } drag)
            {
                if (Item?.Guid == drag.Guid) hint = DragHint.Source;
                // Only equipment and side-pack slots light up: lighting every grid square says nothing.
                else if ((Target.Slot != EquipMask.None || Target.PackSlot || Target.SideSlot >= 0) && _context.CanDrop(drag.Guid, Target, Item)) hint = DragHint.Accepts;
            }
            SetDrag(hint);
        }
        else if (what == NotificationDragEnd) { _dropHover = false; SetDrag(DragHint.None); }
    }

    private void SetDrag(DragHint hint)
    {
        if (_drag == hint) return;
        _drag = hint;
        _caption.AddThemeColorOverride("font_color", hint == DragHint.Accepts ? HudArt.Gold : CaptionColour);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true, Pressed: true } && Item is not null)
        {
            _context.Activate(Item, this);
            AcceptEvent();
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: false })
        {
            // A kit or stone is picked up: this item is its target.
            if (_context.Armed is { } armed && Item is not null && Item.Guid != armed.Guid) { _context.UseArmedOn(Item.Guid); AcceptEvent(); return; }
            _context.Clicked(this);
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right && Item is not null)
        {
            if (_context.Armed is not null) _context.Disarm();
            else if (right.ShiftPressed || _context.RightClick?.Invoke(Item) != true) _context.Inspect(Item, window: !right.ShiftPressed);
            AcceptEvent();
        }
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        if (Item is null) return default;
        var preview = new TextureRect
        {
            Texture = _icon,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = new Vector2(36, 36),
            Position = new Vector2(-18, -18),
            Modulate = new Color(1, 1, 1, 0.85f),
        };
        var holder = new Control();
        holder.AddChild(preview);
        SetDragPreview(holder);
        return InventoryContext.DragData(Item.Guid, Input.IsKeyPressed(Key.Shift));
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        bool can = InventoryContext.ReadDrag(data) is { } drag && _context.CanDrop(drag.Guid, Target, Item);
        ShowDropHover(can);
        return can;
    }

    /// <summary>Shows <c>slot_drop</c> while a dragged item over this slot would land here (subclasses with their own drop rules call it too).</summary>
    protected void ShowDropHover(bool can)
    {
        if (_dropHover == can) return;
        _dropHover = can;
        QueueRedraw();
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (InventoryContext.ReadDrag(data) is { } drag) _context.Drop(drag.Guid, drag.Split, Target, Item);
    }
}
