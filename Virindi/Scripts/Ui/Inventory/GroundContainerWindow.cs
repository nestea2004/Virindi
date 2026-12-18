using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// A chest, corpse or other ground container the player has opened: its items in a grid.
/// Drag items out (or double-click) to take them; closing tells the server we stopped looking.
/// </summary>
public partial class GroundContainerWindow : InventoryPanel
{
    private readonly InventoryContext _context;
    private readonly ItemGrid _grid;

    public GroundContainerWindow(InventoryContext context, uint container) : base("Container")
    {
        _context = context;
        Container = container;
        _grid = new ItemGrid(context, 6, 4);
        Body.AddChild(_grid);
        Closed += () => _context.Actions.CloseContainer(Container);
    }

    public uint Container { get; }

    public void Refresh()
    {
        _grid.Show(Container);
        Title = _context.Model.Get(Container)?.Name is { Length: > 0 } name ? name : "Container";
        Status = $"{_grid.Used}/{_context.Model.CapacityOf(Container)}";
    }
}
