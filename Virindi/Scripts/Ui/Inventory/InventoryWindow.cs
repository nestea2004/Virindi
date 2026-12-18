using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The backpack, built as AC++'s main pack's window (ACUI layouts/windows/main_pack_window):
/// a 2 px thin border round a 350 wide inside on the stone ground; a head row with the shown
/// pack's name and Close (it moves the window); the row of side packs; a line; then the pack's
/// slots, 8 across. Click a side pack to show it, click it again for the main pack; drop an item
/// on a pack to put it inside; drop on a slot to place it there.
/// </summary>
public partial class InventoryWindow : FramelessWindow
{
    /// <summary>Slots across, and the rows shown (AC++ opens it at 13, which shows the 102 of a main pack whole).</summary>
    private const int Columns = 8, Rows = 13;

    // Places, from the window's top left (main_pack.json at 100%).
    private const int Inside = 2, Width = 354, Pad = 10, HeadTop = 8, PacksTop = 38, RuleTop = 84, SlotsTop = 91;
    private static readonly int Height = SlotsTop + Rows * PackArt.Step - 2 + 8 + Inside;

    private readonly InventoryContext _context;
    private readonly ItemGrid _grid;
    private readonly List<ItemSlot> _packTabs = new();
    private readonly Label _title, _status;
    private uint _open;

    /// <summary>One place per side-pack slot the character has (7, or 8 with the augmentation).</summary>
    private void EnsureTabs(int count)
    {
        while (_packTabs.Count < count)
        {
            var tab = new ItemSlot(_context, default, PackArt.Slot);
            tab.Position = new Vector2(Pad + _packTabs.Count * PackArt.Step, PacksTop);
            tab.Size = new Vector2(PackArt.Slot, PackArt.Slot);
            _packTabs.Add(tab);
            AddChild(tab);
        }
        while (_packTabs.Count > count)
        {
            var last = _packTabs[^1];
            _packTabs.RemoveAt(_packTabs.Count - 1);
            last.QueueFree();
        }
    }

    public InventoryWindow(InventoryContext context)
    {
        _context = context;
        Name = "Backpack";
        Layout(new Vector2(Width, Height), new Vector2(Width - Inside - 8 - 24, HeadTop));

        // The name: bold 16 on a 21 line, title gold, 1 black shadow below; up to 4 before Close.
        _title = PackArt.Text("Backpack", PackArt.Bold, 16, PackArt.Name, shadow: 1);
        _title.Position = new Vector2(Pad, HeadTop + 4);
        _title.Size = new Vector2(Width - Inside - 8 - 24 - 4 - Pad, 19);
        _title.ClipText = true;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(_title);
        // Virindi's own: slots used, dim at the head row's right, before Close.
        _status = PackArt.Text("", PackArt.Regular, 13, PackArt.Dim);
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        _status.Position = new Vector2(Pad, HeadTop + 3);
        _status.Size = _title.Size;
        AddChild(_status);

        _grid = new ItemGrid(context, Columns, Rows) { Position = new Vector2(Pad, SlotsTop) };
        _grid.Size = _grid.CustomMinimumSize;
        AddChild(_grid);

        EnsureTabs(PlayerInventory.DefaultSidePacks);

        context.SlotClicked += OnSlotClicked;
        context.OpenPackRequested += Open;
    }

    public override void _Draw()
    {
        PackArt.DrawThinBorder(this, new Rect2(Vector2.Zero, Size));
        var inside = new Rect2(Inside, Inside, Size.X - 2 * Inside, Size.Y - 2 * Inside);
        PackArt.DrawPackGround(this, inside);
        PackArt.DrawRule(this, Inside, RuleTop, inside.Size.X);
    }

    /// <summary>The window's title text (the shown pack's name).</summary>
    public string Title => _title.Text;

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

        EnsureTabs(Math.Min(Columns, _context.SideSlotCount));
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
        _title.Text = openPack?.Name ?? "Backpack";
        _status.Text = $"{_grid.Used}/{model.CapacityOf(OpenContainer)}";
        // Leave the status its room: the name is cut with an ellipsis before it.
        float statusWidth = _status.GetThemeFont("font").GetStringSize(_status.Text, HorizontalAlignment.Left, -1, 13).X;
        _title.Size = new Vector2(Width - Inside - 8 - 24 - 4 - Pad - statusWidth - 8, 19);
    }

    /// <summary>The <paramref name="index"/>th slot of the open container's grid, or null.</summary>
    public ItemSlot? GridSlot(int index) => _grid.SlotAt(index);

    private void OnSlotClicked(ItemSlot slot)
    {
        if (!_packTabs.Contains(slot) || slot.Item is not { } pack || !pack.Type.HasFlag(AcClient.Core.World.ItemType.Container)) return;
        // A second click on the shown pack shows the main pack again.
        Open(pack.Guid == _open ? _context.Model.PlayerGuid : pack.Guid);
    }
}
