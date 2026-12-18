using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The backpack: the open container's item grid on the left, and on the right a column with
/// the main pack and the side packs. Click a pack to open it; drop an item on a pack to put it
/// inside; drop on a grid slot to place it there.
/// </summary>
public partial class InventoryWindow : InventoryPanel
{
    private const int Columns = 6, VisibleRows = 7;

    private readonly InventoryContext _context;
    private readonly ItemGrid _grid;
    private readonly ItemSlot _mainTab;
    private readonly List<ItemSlot> _packTabs = new();
    private uint _open;
    private readonly VBoxContainer _tabs;

    /// <summary>One tab per side-pack slot the character has (7, or 8 with the augmentation).</summary>
    private void EnsureTabs(int count)
    {
        while (_packTabs.Count < count)
        {
            var tab = new ItemSlot(_context, default, ItemSlot.DefaultSize - 4, "Pack");
            _packTabs.Add(tab);
            _tabs.AddChild(tab);
        }
        while (_packTabs.Count > count)
        {
            var last = _packTabs[^1];
            _packTabs.RemoveAt(_packTabs.Count - 1);
            last.QueueFree();
        }
    }

    public InventoryWindow(InventoryContext context) : base("Backpack")
    {
        _context = context;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        Body.AddChild(row);

        _grid = new ItemGrid(context, Columns, VisibleRows);
        row.AddChild(_grid);

        var tabs = new VBoxContainer();
        tabs.AddThemeConstantOverride("separation", 3);
        row.AddChild(tabs);
        _mainTab = new ItemSlot(context, default, ItemSlot.DefaultSize, "Main\npack");
        tabs.AddChild(_mainTab);
        tabs.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        _tabs = tabs;
        EnsureTabs(PlayerInventory.DefaultSidePacks);

        context.SlotClicked += OnSlotClicked;
        context.OpenPackRequested += Open;
    }

    /// <summary>The container whose items are shown: the player's guid for the main pack.</summary>
    public uint OpenContainer => _open == 0 ? _context.Model.PlayerGuid : _open;

    /// <summary>Shows a side pack (or the main pack, as the player's guid) and the window itself.</summary>
    public void Open(uint container)
    {
        _open = container == _context.Model.PlayerGuid ? 0 : container;
        Visible = true;
        Refresh();
    }

    /// <summary>Redraws from the model.</summary>
    public void Refresh()
    {
        var model = _context.Model;
        uint player = model.PlayerGuid;
        var packs = model.SidePacks;
        if (_open != 0 && packs.All(p => p.Guid != _open)) _open = 0; // the open pack was moved away

        EnsureTabs(_context.SideSlotCount);
        _mainTab.Target = new DropTarget(player, model.MainPack.Count);
        _mainTab.Selected = _open == 0;
        _mainTab.Placeholder = AcuiArt.MainPack(open: _open == 0 && Visible);
        for (int i = 0; i < _packTabs.Count; i++)
        {
            var tab = _packTabs[i];
            var pack = i < packs.Count ? packs[i] : null;
            tab.SetItem(pack);
            // Items go inside the pack; packs and foci dropped here take this slot.
            tab.Target = pack is null ? new DropTarget(player, i, PackSlot: true, SideSlot: i)
                : new DropTarget(pack.Guid, model.ItemsOf(pack.Guid).Count, SideSlot: i);
            tab.Selected = pack is not null && pack.Guid == _open;
        }

        _grid.Show(OpenContainer);
        var openPack = _open == 0 ? null : model.Get(_open);
        Title = openPack?.Name ?? "Backpack";
        Status = $"{_grid.Used}/{model.CapacityOf(OpenContainer)}  ·  Burden {model.TotalBurden:N0}";
    }

    /// <summary>The <paramref name="index"/>th slot of the open container's grid, or null.</summary>
    public ItemSlot? GridSlot(int index) => _grid.SlotAt(index);

    private void OnSlotClicked(ItemSlot slot)
    {
        if (slot == _mainTab) Open(_context.Model.PlayerGuid);
        else if (_packTabs.Contains(slot) && slot.Item is { } pack && pack.Type.HasFlag(AcClient.Core.World.ItemType.Container)) Open(pack.Guid);
    }
}
