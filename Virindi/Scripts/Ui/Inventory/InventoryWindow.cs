using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The backpack, built as AC++'s main pack's window (ACUI layouts/windows/main_pack_window):
/// a 2 px thin border round a 350 wide inside on the stone ground; a head row with the shown
/// pack's name and Close (it moves the window); the row of side packs; a line; then the pack's
/// slots, 8 across. The main pack and the side packs show
/// as one bag (<see cref="OneBag"/>): Sort, at the top left, orders it by value or name when it is
/// pressed and at no other time, and a drag moves one item. Click a side pack to show only what
/// is in it, click it again for the one bag; drop an item on a pack to put it inside.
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
    private readonly Button _sort, _stack;
    private readonly StackJoin _join;
    private readonly OptionButton _sortBy;
    private const int SortWidth = 42, SortByWidth = 90, StackWidth = 43, StackLeft = Pad + SortWidth + 3 + SortByWidth + 3, TitleLeft = StackLeft + StackWidth + 5;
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

        // Virindi's own: Sort and what it sorts by. Choosing doesn't sort; pressing Sort does.
        _sort = AcuiArt.LowButton(new Button { Text = "Sort", FocusMode = FocusModeEnum.None });
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) Low(_sort.GetThemeStylebox(state), 6, 6);
        _sort.AddThemeFontOverride("font", PackArt.Regular);
        _sort.Position = new Vector2(Pad, HeadTop);
        _sort.Size = new Vector2(SortWidth, 24);
        _sort.Pressed += SortBag;
        AddChild(_sort);
        _sortBy = new OptionButton { FocusMode = FocusModeEnum.None, FitToLongestItem = false, ClipText = true, TooltipText = "What Sort sorts by: most valuable first, A to Z, the highest level requirement first, or unsorted: back to the order your packs really have" };
        _sortBy.AddThemeFontOverride("font", PackArt.Regular);
        _sortBy.AddThemeFontSizeOverride("font_size", 12);
        foreach (var (state, piece) in new[] { ("normal", "drop_ready"), ("hover", "drop_hover"), ("pressed", "drop_open"), ("hover_pressed", "drop_open") })
            _sortBy.AddThemeStyleboxOverride(state, Low((StyleBox)AcuiArt.DropFace(piece).Duplicate(), 7, 4));
        _sortBy.AddThemeConstantOverride("arrow_margin", 4);
        _sortBy.AddItem("Value", (int)BagSort.Value);
        _sortBy.AddItem("Name", (int)BagSort.Name);
        _sortBy.AddItem("Level", (int)BagSort.Level);
        _sortBy.AddItem("Unsorted", (int)BagSort.Unsorted);
        _sortBy.Selected = (int)GameSettings.Current.BagSort;
        _sortBy.Position = new Vector2(Pad + SortWidth + 3, HeadTop);
        _sortBy.Size = new Vector2(SortByWidth, 24);
        _sortBy.ItemSelected += i => { StopWaiting(); GameSettings.Current.BagSort = (BagSort)(int)i; GameSettings.Current.Save(); };
        AddChild(_sortBy);
        // Stack: joins part stacks of the same thing, in the packs shown.
        _stack = AcuiArt.LowButton(new Button { Text = "Stack", FocusMode = FocusModeEnum.None });
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) Low(_stack.GetThemeStylebox(state), 3, 3);
        _stack.AddThemeFontOverride("font", PackArt.Regular);
        _stack.Position = new Vector2(StackLeft, HeadTop);
        _stack.Size = new Vector2(StackWidth, 24);
        _stack.Pressed += StackItems;
        AddChild(_stack);
        _join = new StackJoin(ShownItems, (from, to, amount) => _context.Actions.MergeStacks(from, to, amount));
        _join.Joined += context.RaiseStackJoined;

        // The name: bold 16 on a 21 line, title gold, 1 black shadow below; up to 4 before Close.
        _title = PackArt.Text("Backpack", PackArt.Bold, 16, PackArt.Name, shadow: 1);
        _title.Position = new Vector2(TitleLeft, HeadTop + 4);
        _title.Size = new Vector2(Width - Inside - 8 - 24 - 4 - TitleLeft, 19);
        _title.ClipText = true;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(_title);
        // Virindi's own: slots used, dim at the head row's right, before Close.
        _status = PackArt.Text("", PackArt.Regular, 13, PackArt.Dim);
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        _status.Position = new Vector2(TitleLeft, HeadTop + 3);
        _status.Size = _title.Size;
        AddChild(_status);

        _grid = new ItemGrid(context, Columns, Rows) { Position = new Vector2(Pad, SlotsTop) };
        _grid.Size = _grid.CustomMinimumSize;
        AddChild(_grid);

        EnsureTabs(PlayerInventory.DefaultSidePacks);
        AddChild(Components = new ComponentsPanel(context, this));

        context.SlotClicked += OnSlotClicked;
        context.OpenPackRequested += Open;
        context.BagArranged += Refresh;
        context.Bag.Placed += StopWaiting;
    }

    public override void _Ready()
    {
        // Again, now that the window's theme and its font apply: the first sizes were held up by the default ones.
        _sort.Size = new Vector2(SortWidth, 24);
        _sortBy.Size = new Vector2(SortByWidth, 24);
        _stack.Size = new Vector2(StackWidth, 24);
    }

    /// <summary>A button face without room above and below the text, so it fits the head row's 24.</summary>
    private static StyleBox Low(StyleBox face, float left, float right)
    {
        (face.ContentMarginLeft, face.ContentMarginTop, face.ContentMarginRight, face.ContentMarginBottom) = (left, 0, right, 0);
        return face;
    }

    /// <summary>Joins the part stacks shown (the Stack button); pressed again while it works, it stops.</summary>
    public void StackItems()
    {
        if (_join.Running) _join.Stop();
        else _join.Start();
        ShowStacking();
    }

    private IEnumerable<AcClient.Core.World.WorldObject> ShownItems() => _open == 0 ? _context.Bag.Items() : _context.Model.ItemsOf(_open);

    private void ShowStacking()
    {
        _stack.Text = _join.Running ? "..." : "Stack";
        _stack.Disabled = !_join.Running && StackJoin.Next(ShownItems()) is null;
        _stack.TooltipText = _join.Running ? "Combining stacks: press to stop" : _stack.Disabled ? "Nothing to combine"
            : _open == 0 ? "Combine part stacks of the same item, across all your packs" : "Combine part stacks of the same item in this pack";
    }

    /// <summary>Sorts the one bag, once (the Sort button).</summary>
    public void SortBag()
    {
        if (GameSettings.Current.BagSort == BagSort.Level)
        {
            // An item's level is only in its appraisal: ask for the ones not looked at yet, and sort when they are in.
            _toAsk = new Queue<uint>(Unknown().Select(o => o.Guid));
            if (_toAsk.Count > 0 && _context.RequestAppraisal is not null)
            {
                _waited = 0;
                _sort.Text = "...";
                return;
            }
        }
        SortNow();
    }

    private const int AskedPerFrame = 3;
    private const double LongestWait = 6;
    private Queue<uint>? _toAsk; // null when no sort is waiting
    private double _waited;

    private IEnumerable<AcClient.Core.World.WorldObject> Unknown() => _context.Bag.Items().Where(o => LevelRequirement.MayHave(o) && _context.Appraisal?.Invoke(o.Guid) is null);

    private void StopWaiting()
    {
        _toAsk = null;
        _sort.Text = "Sort";
    }

    private void SortNow()
    {
        StopWaiting();
        _context.Bag.Sort(GameSettings.Current.BagSort, o => _context.Appraisal?.Invoke(o.Guid) is { } a ? LevelRequirement.Of(a) : 0);
        _grid.ScrollVertical = 0;
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (_join.Running)
        {
            try { _join.Step(delta); }
            catch (InvalidOperationException) { _join.Stop(); /* not connected */ }
            if (!_join.Running) ShowStacking();
        }
        if (_toAsk is null) return;
        _waited += delta;
        for (int i = 0; i < AskedPerFrame && _toAsk.TryDequeue(out uint guid); i++)
            try { _context.RequestAppraisal?.Invoke(guid); }
            catch (InvalidOperationException) { /* not connected */ }
        if (_waited >= LongestWait || (_toAsk.Count == 0 && !Unknown().Any())) SortNow();
    }

    public override void _Draw()
    {
        PackArt.DrawThinBorder(this, new Rect2(Vector2.Zero, Size));
        var inside = new Rect2(Inside, Inside, Size.X - 2 * Inside, Size.Y - 2 * Inside);
        PackArt.DrawPackGround(this, inside);
        PackArt.DrawRule(this, Inside, RuleTop, inside.Size.X);
    }

    /// <summary>The spell components, in a drawer at the side.</summary>
    public ComponentsPanel Components { get; }

    /// <summary>The window's title text (the shown pack's name).</summary>
    public string Title => _title.Text;

    /// <summary>The container whose items are shown: the player's guid for the one bag.</summary>
    public uint OpenContainer => _open == 0 ? _context.Model.PlayerGuid : _open;

    /// <summary>Shows a side pack (or everything, as the player's guid) and the window itself.</summary>
    public void Open(uint container)
    {
        uint open = container == _context.Model.PlayerGuid ? 0 : container;
        if (open != _open) { _grid.ScrollVertical = 0; _join.Stop(); }
        _open = open;
        Visible = true;
        Refresh();
    }

    /// <summary>Redraws from the model.</summary>
    public void Refresh()
    {
        Components.Refresh();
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

        int used, capacity;
        if (_open == 0)
        {
            var items = _context.Bag.Items();
            (used, capacity) = (items.Count, _context.Bag.Capacity);
            _grid.Fill(Math.Max(capacity, used), i => i < used ? items[i] : null, _ => new DropTarget(OneBag: true));
        }
        else
        {
            _grid.Show(_open);
            (used, capacity) = (_grid.Used, model.CapacityOf(_open));
        }
        ShowStacking();
        _sort.Disabled = _open != 0;
        _sort.TooltipText = _open == 0 ? "Sort everything you carry, once" : "Click this pack again to go back to the one bag, which can be sorted";
        var openPack = _open == 0 ? null : model.Get(_open);
        _title.Text = openPack?.Name ?? "Backpack";
        _status.Text = $"{used}/{capacity}";
        // Leave the status its room: the name is cut with an ellipsis before it.
        float statusWidth = _status.GetThemeFont("font").GetStringSize(_status.Text, HorizontalAlignment.Left, -1, 13).X;
        _title.Size = new Vector2(Width - Inside - 8 - 24 - 4 - TitleLeft - statusWidth - 8, 19);
    }

    /// <summary>The <paramref name="index"/>th slot of the open container's grid, or null.</summary>
    public ItemSlot? GridSlot(int index) => _grid.SlotAt(index);

    private void OnSlotClicked(ItemSlot slot)
    {
        if (!_packTabs.Contains(slot) || slot.Item is not { } pack || !pack.Type.HasFlag(AcClient.Core.World.ItemType.Container)) return;
        // A second click on the shown pack shows everything again.
        Open(pack.Guid == _open ? _context.Model.PlayerGuid : pack.Guid);
    }
}
