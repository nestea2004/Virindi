using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The Ust's window, in the trade window's look. Drop items from your packs on it (or right-click
/// them while it is open); a click takes one back out. Salvage turns them into bags, and partly
/// filled bags put in with them are topped up. Opens when the Ust is used.
/// </summary>
public partial class SalvageWindow : FramelessWindow
{
    private const int Width = 300, Height = 408, Head = 36, Columns = 6, Rows = 4, Side = 18;
    private const int BoxTop = 48, BoxWidth = 264, BoxHeight = 174;

    private readonly InventoryContext _context;
    private readonly ItemGrid _grid;
    private readonly Label _summary;
    private readonly Button _salvage, _clear;
    private readonly List<uint> _items = new();
    private uint _ust;

    /// <summary>Sends the items to be salvaged: the Ust, then what is in it.</summary>
    public Action<uint, IReadOnlyCollection<uint>>? Salvage { get; set; }

    /// <summary>Raised when what is in the Ust changes.</summary>
    public event Action? ItemsChanged;

    public SalvageWindow(InventoryContext context)
    {
        _context = context;
        Name = "Salvage";
        Visible = false;
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));
        Text("Salvage", PackArt.Bold, 16, PackArt.Name, new Rect2(Side, 11, Width - 70, 21));
        _grid = new ItemGrid(context, Columns, Rows) { MakeSlot = () => new SalvageSlot(this), Position = new Vector2(Side + 4, BoxTop + 4) };
        _grid.Size = new Vector2(BoxWidth - 8, BoxHeight - 8);
        AddChild(_grid);
        _summary = Text("", PackArt.Regular, 14, PackArt.Dim, new Rect2(Side, BoxTop + BoxHeight + 8, BoxWidth, 120));
        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _summary.VerticalAlignment = VerticalAlignment.Top;
        _summary.ClipText = true;

        _salvage = PackArt.RedButton("Salvage", new Vector2(127, 32));
        _salvage.Position = new Vector2(Side, Height - 50);
        _salvage.TooltipText = "Break these down into bags of salvage. This can't be undone.";
        _salvage.Pressed += SalvagePressed;
        AddChild(_salvage);
        _clear = PackArt.RedButton("Clear", new Vector2(127, 32));
        _clear.Position = new Vector2(Side + 137, Height - 50);
        _clear.TooltipText = "Take everything back out";
        _clear.Pressed += Empty;
        AddChild(_clear);

        Refresh();
    }

    public override void _EnterTree() => _context.Model.Changed += OnInventoryChanged;
    public override void _ExitTree() => _context.Model.Changed -= OnInventoryChanged;

    // Inventory changes can arrive on the network thread. Check the window on the main thread.
    private void OnInventoryChanged() => Callable.From(Prune).CallDeferred();

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, Head);
        PackArt.DrawListBox(this, new Rect2(Side, BoxTop, BoxWidth, BoxHeight));
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    /// <summary>Opens for this Ust; using it again closes the window.</summary>
    public void Toggle(WorldObject ust)
    {
        if (Visible) { OnClosePressed(); return; }
        _ust = ust.Guid;
        Visible = true;
        MoveToFront();
        Refresh();
    }

    public void Close() => OnClosePressed();

    protected override void OnClosePressed()
    {
        Empty();
        base.OnClosePressed();
    }

    public bool Holds(uint guid) => _items.Contains(guid);

    /// <summary>
    /// Puts an item in (a drop, or a right-click in your packs while the window is open), or takes
    /// it out again; says why when it can't go in. False only when the window isn't open.
    /// </summary>
    public bool Offer(uint guid)
    {
        if (!Visible || _context.Model.Get(guid) is not { } item) return false;
        if (_items.Contains(guid)) Remove(guid);
        else if (Salvaging.Refusal(item, _context.Model.IsCarried(guid)) is { } why) _context.Notice?.Invoke(why);
        else { _items.Add(guid); Changed(); }
        return true;
    }

    private void Remove(uint guid)
    {
        if (_items.Remove(guid)) Changed();
    }

    private void Empty()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Changed();
    }

    /// <summary>Drops whatever left your packs (sold, dropped) or was put on from the list, and closes when the Ust itself has gone.</summary>
    private void Prune()
    {
        if (!IsInstanceValid(this) || !IsInsideTree() || !Visible) return;
        if (_items.RemoveAll(g => _context.Model.Get(g) is not { } o || Salvaging.Refusal(o, _context.Model.IsCarried(g)) is not null) > 0) Changed();
        if (!_context.Model.IsCarried(_ust)) OnClosePressed();
    }

    private void Changed()
    {
        Refresh();
        ItemsChanged?.Invoke();
    }

    private void SalvagePressed()
    {
        if (_items.Count == 0) return;
        var items = _items.ToArray();
        Empty();
        Salvage?.Invoke(_ust, items);
    }

    private void Refresh()
    {
        var items = _items.Select(_context.Model.Get).OfType<WorldObject>().ToList();
        _grid.Fill(Math.Max(Columns * Rows, items.Count), i => i < items.Count ? items[i] : null);
        _salvage.Disabled = _clear.Disabled = items.Count == 0;
        _summary.Text = items.Count == 0
            ? "Drop items from your packs here, or right-click them. Bags that aren't full can go in too: the same material tops them up."
            : string.Join("\n", Salvaging.Summary(items));
        _summary.TooltipText = items.Count == 0 ? "" : _summary.Text;
        _summary.MouseFilter = MouseFilterEnum.Pass;
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data) =>
        InventoryContext.ReadDrag(data) is { } drag && !_items.Contains(drag.Guid) && _context.Model.Get(drag.Guid) is { } item
        && Salvaging.Refusal(item, _context.Model.IsCarried(drag.Guid)) is null;

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (InventoryContext.ReadDrag(data) is { } drag) Offer(drag.Guid);
    }

    private Label Text(string text, Font font, int size, Color colour, Rect2 at)
    {
        var label = PackArt.Text(text, font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        AddChild(label);
        return label;
    }

    /// <summary>A slot in the Ust: hovering explains its item, a click takes it back out.</summary>
    private sealed partial class SalvageSlot(SalvageWindow window) : ItemSlot(window._context, default, PackArt.Slot)
    {
        protected override bool MarksOffered => false;
        public override Variant _GetDragData(Vector2 atPosition) => default;
        public override bool _CanDropData(Vector2 atPosition, Variant data) => window._CanDropData(atPosition, data);
        public override void _DropData(Vector2 atPosition, Variant data) => window._DropData(atPosition, data);

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } || Item is null) return;
            window.Remove(Item.Guid);
            AcceptEvent();
        }
    }
}
