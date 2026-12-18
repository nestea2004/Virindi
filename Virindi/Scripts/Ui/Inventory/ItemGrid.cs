using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// A scrolling grid of <see cref="ItemSlot"/>s for one container: one slot per capacity, the
/// items in slot order and empty slots after them. Dropping on any slot puts the item there.
/// </summary>
public partial class ItemGrid : ScrollContainer
{
    private readonly InventoryContext _context;
    private readonly GridContainer _grid;
    private readonly List<ItemSlot> _slots = new();

    public ItemGrid(InventoryContext context, int columns, int visibleRows)
    {
        _context = context;
        HorizontalScrollMode = ScrollMode.Disabled;
        CustomMinimumSize = new Vector2(columns * (ItemSlot.DefaultSize + 3) + 12, visibleRows * (ItemSlot.DefaultSize + 3));
        _grid = new GridContainer { Columns = columns };
        _grid.AddThemeConstantOverride("h_separation", 3);
        _grid.AddThemeConstantOverride("v_separation", 3);
        AddChild(_grid);
    }

    /// <summary>The container shown (a pack's guid, the player's for the main pack, or a chest's).</summary>
    public uint Container { get; private set; }

    /// <summary>Shows <paramref name="container"/>'s items in <paramref name="capacity"/> slots.</summary>
    public void Show(uint container)
    {
        Container = container;
        var items = _context.Model.ItemsOf(container);
        int capacity = Math.Max(_context.Model.CapacityOf(container), items.Count);

        while (_slots.Count < capacity)
        {
            var slot = new ItemSlot(_context, default);
            _slots.Add(slot);
            _grid.AddChild(slot);
        }
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            slot.Visible = i < capacity;
            // A drop on an empty slot lands after the last item.
            slot.Target = new DropTarget(container, Math.Min(i, items.Count));
            slot.SetItem(i < items.Count ? items[i] : null);
        }
    }

    /// <summary>The <paramref name="index"/>th slot shown, or null.</summary>
    public ItemSlot? SlotAt(int index) => index >= 0 && index < _slots.Count && _slots[index].Visible ? _slots[index] : null;

    public int Used => _context.Model.ItemsOf(Container).Count;
}
