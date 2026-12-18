using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// A scrolling grid of <see cref="ItemSlot"/>s for one container: one slot per capacity, the
/// items in slot order and empty slots after them. Dropping on any slot puts the item there.
/// Laid out on AC++'s grid: 40 slots, 2 apart. Down (the main pack's window): when the pack has
/// more places than the rows show, the last column gives way to the chain scrollbar, flush with
/// the slots' right edge. Across (loot, vendor): one row with the horizontal chain scrollbar under it.
/// </summary>
public partial class ItemGrid : ScrollContainer
{
    private readonly InventoryContext _context;
    private readonly GridContainer _grid;
    private readonly List<ItemSlot> _slots = new();
    private readonly int _columns, _rows;
    private readonly bool _across;

    /// <param name="across">One row that scrolls sideways (<paramref name="columns"/> slots show), instead of rows that scroll down.</param>
    public ItemGrid(InventoryContext context, int columns, int visibleRows, bool across = false)
    {
        _context = context;
        _columns = columns;
        _rows = across ? 1 : visibleRows;
        _across = across;
        HorizontalScrollMode = across ? ScrollMode.Auto : ScrollMode.Disabled;
        VerticalScrollMode = across ? ScrollMode.Disabled : ScrollMode.Auto;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddThemeConstantOverride("scrollbar_h_separation", 0);
        AddThemeConstantOverride("scrollbar_v_separation", 0);
        if (across) PackArt.ChainScrollBar(GetHScrollBar());
        else AcuiArt.ChainScrollBar(GetVScrollBar());
        CustomMinimumSize = new Vector2(columns * PackArt.Step - 2, _rows * PackArt.Step - 2 + (across ? 18 : 0));
        _grid = new GridContainer { Columns = across ? 1 : columns };
        _grid.AddThemeConstantOverride("h_separation", 2);
        _grid.AddThemeConstantOverride("v_separation", 2);
        AddChild(_grid);
        // The wheel: a row a notch down; three slots a notch across.
        ScrollVerticalCustomStep = PackArt.Step;
        ScrollHorizontalCustomStep = 3 * PackArt.Step;
    }

    /// <summary>The container shown (a pack's guid, the player's for the main pack, or a chest's).</summary>
    public uint Container { get; private set; }

    /// <summary>Called for each new slot, so a window can give it its own behaviour.</summary>
    public Func<ItemSlot>? MakeSlot { get; init; }

    /// <summary>Shows <paramref name="container"/>'s items in <paramref name="capacity"/> slots.</summary>
    public void Show(uint container)
    {
        Container = container;
        var items = _context.Model.ItemsOf(container);
        int capacity = Math.Max(_context.Model.CapacityOf(container), items.Count);
        Fill(capacity, i => i < items.Count ? items[i] : null, i => new DropTarget(container, Math.Min(i, items.Count)));
    }

    /// <summary>Shows any list of items in <paramref name="count"/> slots (a vendor's stock, a list to buy).</summary>
    public void Fill(int count, Func<int, AcClient.Core.World.WorldObject?> item, Func<int, DropTarget>? target = null)
    {
        while (_slots.Count < count)
        {
            var slot = MakeSlot?.Invoke() ?? new ItemSlot(_context, default);
            _slots.Add(slot);
            _grid.AddChild(slot);
        }
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            slot.Visible = i < count;
            // A drop on an empty slot lands after the last item.
            slot.Target = target?.Invoke(i) ?? default;
            slot.SetItem(i < count ? item(i) : null);
        }
        if (_across) _grid.Columns = Math.Max(1, count);
        // More places than show: the last column makes room for the scrollbar.
        else _grid.Columns = count > _columns * _rows ? _columns - 1 : _columns;
    }

    /// <summary>The slots, in order (only the first <see cref="Shown"/> are visible).</summary>
    public IReadOnlyList<ItemSlot> Slots => _slots;

    public int Shown => _slots.Count(s => s.Visible);

    /// <summary>The <paramref name="index"/>th slot shown, or null.</summary>
    public ItemSlot? SlotAt(int index) => index >= 0 && index < _slots.Count && _slots[index].Visible ? _slots[index] : null;

    public int Used => _context.Model.ItemsOf(Container).Count;
}
