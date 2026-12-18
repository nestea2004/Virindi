using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// A chest, corpse or other ground container the player has opened, built as AC++'s loot window
/// (ACUI layouts/windows/loot): no title bar; the top row holds the container's slot, its pack
/// places and Close; under it the items in one row in a list_box, the chain scrollbar along its
/// foot while the row holds more than fits. Drag items out (or double-click) to take them;
/// closing tells the server we stopped looking. The container's name shows as its slot's tooltip.
/// </summary>
public partial class GroundContainerWindow : FramelessWindow
{
    // Places, from the window's top left (chest.json at 100%): 908 by 146 with its 4 frame.
    private const int Width = 908, Height = 146, RowTop = 16, BoxLeft = 18, BoxTop = 66, BoxWidth = 872, BoxHeight = 62;
    private const int PackPlaces = 18;

    private readonly InventoryContext _context;
    private readonly ItemGrid _grid;
    private readonly OwnSlot _own;
    private readonly List<ItemSlot> _places = new();

    public GroundContainerWindow(InventoryContext context, uint container)
    {
        _context = context;
        Container = container;
        Name = "Loot";
        Layout(new Vector2(Width, Height), new Vector2(866, RowTop));

        // The container's own slot, shown selected: its items are the ones in the row.
        _own = new OwnSlot(context, container) { Position = new Vector2(BoxLeft, RowTop), Selected = true };
        AddChild(_own);
        // Its pack places (AC++: as many as it can hold side packs, 18 at this width), empty here.
        for (int i = 0; i < PackPlaces; i++)
        {
            var place = new ItemSlot(context, default, PackArt.Slot) { Position = new Vector2(72 + i * PackArt.Step, RowTop), MouseFilter = MouseFilterEnum.Pass };
            place.Visible = false;
            _places.Add(place);
            AddChild(place);
        }

        // The item row: slots from 4, 4 inside the box, 21 of them in its width.
        _grid = new ItemGrid(context, 21, 1, across: true) { Position = new Vector2(BoxLeft + 4, BoxTop + 4) };
        _grid.Size = new Vector2(BoxWidth - 8, BoxHeight - 4);
        AddChild(_grid);
        Closed += () => _context.Actions.CloseContainer(Container);
    }

    public uint Container { get; }

    /// <summary>The window's title: the container's name.</summary>
    public string Title { get; private set; } = "Container";

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size);
        PackArt.DrawListBox(this, new Rect2(BoxLeft, BoxTop, BoxWidth, BoxHeight));
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    public void Refresh()
    {
        _grid.Show(Container);
        var me = _context.Model.Get(Container);
        Title = me?.Name is { Length: > 0 } name ? name : "Container";
        _own.SetItem(me);
        _own.Selected = true;
        int packs = Math.Clamp(me?.Details.ContainersCapacity ?? 0, 0, PackPlaces);
        for (int i = 0; i < _places.Count; i++) _places[i].Visible = i < packs;
    }

    /// <summary>The container's own slot: dropping here puts an item in it; the container itself can't be dragged.</summary>
    private sealed partial class OwnSlot(InventoryContext context, uint container) : ItemSlot(context, new DropTarget(container, 0), PackArt.Slot)
    {
        public override Variant _GetDragData(Vector2 atPosition) => default;
    }
}
