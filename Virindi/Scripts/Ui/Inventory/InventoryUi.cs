using AcClient.Core.Dat;
using AcClient.Core.Session;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The inventory front end: the backpack window (the Inventory key, I by default, or the pack on
/// the bag bar), the paperdoll (Equipment key, P), a window per open ground container, dropping onto the world to drop an
/// item, and the hover tooltips of every item slot (<see cref="ItemTooltipHost"/>). Keeps the bag bar's free-slot counts
/// and burden meter current. Follows <see cref="PlayerInventory.Changed"/> (any thread) and redraws on the next
/// frame. Add it once under the world screen.
/// </summary>
public partial class InventoryUi : Node
{
    private readonly InventoryContext _context;
    private readonly BagBar? _bags;
    private readonly Func<bool> _isTyping;
    private readonly Dictionary<uint, GroundContainerWindow> _ground = new();
    private Control _root = null!;
    private WorldDropZone _worldDrop = null!;
    private volatile bool _dirty = true;
    // The client survives a return to character select. Release every binding to this world's UI.
    private Action? _unbindClient;

    private void DeferWhileActive(Action action) => Callable.From(() =>
    {
        if (IsInstanceValid(this) && IsInsideTree()) action();
    }).CallDeferred();

    public InventoryUi(PlayerInventory model, IInventoryActions actions, ItemIcons? icons, BagBar? bags = null, Func<bool>? isTyping = null)
    {
        Name = "Inventory";
        _context = new InventoryContext(model, actions, icons);
        _bags = bags;
        _isTyping = isTyping ?? (() => false);
        Backpack = new InventoryWindow(_context) { Visible = false };
        Paperdoll = new PaperdollWindow(_context) { Visible = false };
        Equipment = new EquipmentView(_context);
        Vendor = new VendorWindow(_context);
        Trade = new TradeWindow(_context);
        Salvage = new SalvageWindow(_context);
        Tinkering = new TinkeringWindow(_context);
        Backpack.Components.Shop = () => Vendor.Visible ? Vendor.Shop : null;
        Backpack.Components.Buy = Vendor.ListToBuy;
        Backpack.Components.Opened += ClearOfComponents;
        Salvage.ItemsChanged += _context.RaiseOfferedChanged;
        _context.SalvageRequested = OpenSalvage;
        // Items in the sell box or the trade are marked in your packs.
        _context.Offered = guid => Vendor.IsSelling(guid) || Trade.Session.IsOffered(guid) || Salvage.Holds(guid);
        Trade.Session.Changed += _context.RaiseOfferedChanged;
        Trade.Session.Closed += _context.RaiseOfferedChanged;
        // While a trade, the Ust or a vendor is open, right-clicking an item in your packs puts it in.
        _context.RightClick = item => Trade.Offer(item.Guid)
            || Salvage.Offer(item.Guid)
            || (Vendor.Visible && Vendor.CanSell(item.Guid) && Vendor.AddToSale(item.Guid) >= 0);
    }

    /// <summary>The trade window (opens when a trade with another player starts).</summary>
    public TradeWindow Trade { get; }

    /// <summary>The crafting question: tool, item and chance of success (opens when the server asks).</summary>
    public TinkeringWindow Tinkering { get; }

    private readonly Dictionary<ServerQuestion, Options.QuestionWindow> _asking = new();

    /// <summary>
    /// The server's yes/no questions: a craft question in the tinkering window, the rest in a
    /// question window. Each waits a moment first, so one an automation answers at once (Mag-Tools'
    /// auto-confirm, its tinkering minimum, a plugin) never shows.
    /// </summary>
    private static void BindQuestions(InventoryUi ui, GameClient client)
    {
        ui.Tinkering.Answer = (q, yes) => Send(client, q, yes);
        void Asked(ServerQuestion q) => ui.DeferWhileActive(() => ui.OnQuestion(client, q));
        void Closed(ServerQuestion q) => ui.DeferWhileActive(() => ui.OnQuestionClosed(q));
        client.Questions.Asked += Asked;
        client.Questions.Closed += Closed;
        ui._unbindClient += () =>
        {
            client.Questions.Asked -= Asked;
            client.Questions.Closed -= Closed;
        };
    }

    private static void Send(GameClient client, ServerQuestion q, bool yes)
    {
        try { client.AnswerQuestion((uint)q.Kind, q.Context, yes); }
        catch (InvalidOperationException) { /* not connected */ }
    }

    private void OnQuestion(GameClient client, ServerQuestion q)
    {
        if (!IsInsideTree()) return;
        GetTree().CreateTimer(0.4).Timeout += () =>
        {
            if (!IsInstanceValid(this) || !IsInsideTree() || !client.Questions.IsOpen(q)) return;
            if (q.Kind == QuestionKind.Craft) { Tinkering.Show(q); return; }
            var window = Options.QuestionWindow.Ask(_root, q.Title, q.Prompt,
                (q.Kind is QuestionKind.SwearAllegiance or QuestionKind.Fellowship ? "Accept" : "Yes", () => { _asking.Remove(q); Send(client, q, true); }),
                (q.Kind is QuestionKind.SwearAllegiance or QuestionKind.Fellowship ? "Decline" : "No", () => { _asking.Remove(q); Send(client, q, false); }));
            window.Dismissed = () => { _asking.Remove(q); Send(client, q, false); };
            _asking[q] = window;
        };
    }

    private void OnQuestionClosed(ServerQuestion q)
    {
        Tinkering.Withdraw(q);
        if (_asking.Remove(q, out var window) && IsInstanceValid(window)) window.Close();
    }

    /// <summary>The Ust's window (opens when it is used).</summary>
    public SalvageWindow Salvage { get; }

    private void OpenSalvage(AcClient.Core.World.WorldObject ust)
    {
        Salvage.Toggle(ust);
        if (Salvage.Visible && !Backpack.Visible) Backpack.Open(_context.Model.PlayerGuid);
    }

    /// <summary>Salvaging by hand: the items go to the server, and what they gave comes back as chat lines.</summary>
    private static void BindSalvage(InventoryUi ui, GameClient client)
    {
        ui.Salvage.Salvage = (ust, items) =>
        {
            try { client.SendAction(seq => Salvaging.Salvage(seq, ust, items)); }
            catch (InvalidOperationException) { /* not connected */ }
        };
        void OnSalvage(AcClient.Core.Messages.GameMessage m)
        {
            if (m.Opcode != AcClient.Core.Messages.Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                if ((uint)AcClient.Core.Messages.GameEventHeader.Read(ref r).Type != Salvaging.ResultEvent) return;
                var lines = Salvaging.ReadResult(ref r);
                ui.DeferWhileActive(() => { foreach (string line in lines) ui.Context.Say?.Invoke(line); });
            }
            catch (System.IO.EndOfStreamException) { }
        }
        client.UnhandledMessage += OnSalvage;
        ui._unbindClient += () => client.UnhandledMessage -= OnSalvage;
    }

    /// <summary>The vendor window (opens when the server sends a shop).</summary>
    public VendorWindow Vendor { get; }

    /// <summary>The equipment slots and character model, for the character sheet to show.</summary>
    public EquipmentView Equipment { get; }

    /// <summary>When set, the paperdoll key opens this (the character sheet) instead of the separate paperdoll window.</summary>
    public Action? PaperdollKey { get; set; }

    /// <summary>
    /// The trade window on the real client: the server's trade events (read on the network thread,
    /// applied on the main one) and the trade actions.
    /// </summary>
    private static void BindTrade(InventoryUi ui, GameClient client)
    {
        var trade = ui.Trade;
        trade.Find = guid => client.Objects.TryGetValue(guid, out var o) ? o : null;
        trade.AddItem = client.AddToTrade;
        trade.Accept = client.AcceptTrade;
        trade.Decline = client.DeclineTrade;
        trade.Reset = client.ResetTrade;
        trade.CloseTrade = client.CloseTrade;
        void OnTrade(AcClient.Core.Messages.GameMessage m)
        {
            if (m.Opcode != AcClient.Core.Messages.Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                var header = AcClient.Core.Messages.GameEventHeader.Read(ref r);
                if (AcClient.Core.Automation.MagTools.Items.ItemToolsMessages.ReadTrade((uint)header.Type, ref r) is { } e)
                    ui.DeferWhileActive(() => trade.Session.Apply(e, client.Inventory.PlayerGuid));
            }
            catch (System.IO.EndOfStreamException) { }
        }
        client.UnhandledMessage += OnTrade;
        ui._unbindClient += () => client.UnhandledMessage -= OnTrade;
    }

    /// <summary>
    /// The usual wiring: the client's inventory, actions sent to the server, icons from the dats,
    /// and for the tooltips the client's cached appraisals (asked for quietly on hover), spell
    /// names, and the character sheet (unmet requirements, carrying capacity).
    /// </summary>
    public static InventoryUi ForClient(GameClient client, DatCollection? dats, BagBar? bags = null, Func<bool>? isTyping = null)
    {
        var ui = new InventoryUi(client.Inventory, new ClientInventoryActions(client), dats is null ? null : new ItemIcons(dats), bags, isTyping);
        var context = ui.Context;
        BindTrade(ui, client);
        BindSalvage(ui, client);
        BindQuestions(ui, client);
        context.Appraisal = guid => client.Appraisals.TryGetValue(guid, out var a) ? a : null;
        context.RequestAppraisal = client.Appraise;
        CharacterRules? rules = null;
        if (dats is not null)
        {
            var spells = Virindi.Ui.Combat.SpellData.For(dats);
            context.SpellName = id => spells.Spell(id)?.Name;
            try { rules = CharacterRules.Load(dats.Portal); }
            catch (Exception e) { GD.PushWarning($"Skill table not loaded, so tooltips can't check skill requirements: {e.Message}"); }
        }
        var stats = client.Character;
        context.Wielder = new CharacterWielder(stats, rules is null ? null : rules.Skill);
        // Side-pack slots: the character's ContainersCapacity (7, +1 with the augmentation), from
        // the PlayerDescription and its updates, else what the player object was created with.
        context.SidePackSlots = () =>
        {
            int? fromSheet; lock (stats.SyncRoot) fromSheet = stats.PackSlots;
            return fromSheet ?? (client.PlayerGuid is { } me && client.Objects.TryGetValue(me, out var self) ? self.Details.ContainersCapacity : null);
        };
        // Vendors: the server's shop opens the window; buying and selling go back to it.
        ui.Vendor.BuyAction = (vendor, items, currency) => { try { client.VendorBuy(vendor, items, currency); } catch (InvalidOperationException) { } };
        ui.Vendor.SellAction = (vendor, items) => { try { client.VendorSell(vendor, items); } catch (InvalidOperationException) { } };
        ui.Vendor.ClosedByPlayer += client.CloseVendor;
        void OnVendorOpened(VendorInfo shop) => ui.DeferWhileActive(() =>
        {
            string? name = client.Objects.TryGetValue(shop.Guid, out var v) ? v.Name : null;
            ui.Vendor.ShowShop(shop, name);
            if (!ui.Backpack.Visible) { ui.Backpack.Open(client.Inventory.PlayerGuid); }
            ui.ClearOfComponents();
        });
        client.VendorOpened += OnVendorOpened;
        ui._unbindClient += () => client.VendorOpened -= OnVendorOpened;
        context.BurdenCapacity = () => client.BurdenCapacity;
        var components = ui.Backpack.Components;
        if (dats is not null) components.Known = AcClient.Core.Dat.Spells.SpellComponents.Load(dats.Portal);
        components.Levels = () => client.Components.Levels;
        components.Keep = (wcid, amount) => { try { client.KeepComponents(wcid, amount); } catch (InvalidOperationException) { /* not connected */ } };
        return ui;
    }

    public InventoryWindow Backpack { get; }
    public PaperdollWindow Paperdoll { get; }
    public InventoryContext Context => _context;

    /// <summary>Draws the tooltip of the hovered slot (made in _Ready).</summary>
    public ItemTooltipHost Tooltips { get; private set; } = null!;

    public override void _Ready()
    {
        // Below the HUD: catches drops that land on the open world while a drag is on.
        var dropLayer = new CanvasLayer { Layer = 0 };
        AddChild(dropLayer);
        _worldDrop = new WorldDropZone(_context);
        dropLayer.AddChild(_worldDrop);

        // Above the HUD: the windows.
        var layer = new CanvasLayer { Layer = 2 };
        AddChild(layer);
        _root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_root);
        _root.AddChild(Backpack);
        _root.AddChild(Paperdoll);
        _root.AddChild(Vendor);
        _root.AddChild(Trade);
        _root.AddChild(Salvage);
        _root.AddChild(Tinkering);
        // Shift-dragging a stack asks how many to take: above every window.
        var splitLayer = new CanvasLayer { Layer = 3 };
        AddChild(splitLayer);
        var split = new SplitAmountPopup { Theme = _root.Theme };
        splitLayer.AddChild(split);
        _context.AskAmount = (item, answer) => split.Ask(item, split.GetViewport().GetMousePosition(), answer);

        // Above everything: the hover tooltips.
        Tooltips = new ItemTooltipHost(_context);
        AddChild(Tooltips);

        var view = GetViewport().GetVisibleRect().Size;
        // Bottom right, over the bag bar and the quick bar (Virindi's place for it).
        Backpack.Position = new Vector2(view.X - Backpack.Size.X - 16, Math.Max(0, view.Y - Backpack.Size.Y - 110));
        // Once the HUD has placed the bag bar: just above it, right edges lined up.
        DeferWhileActive(PlaceBackpack);
        Paperdoll.Position = new Vector2(view.X - 790, view.Y - 600);
        // AC++ opens it at the middle of the screen, low.
        Vendor.Position = new Vector2(Math.Max(0, (view.X - Vendor.Size.X) / 2), Math.Max(0, view.Y - Vendor.Size.Y - 230));
        // The trade window: the middle of the screen, a little above centre.
        Trade.Position = new Vector2(Math.Max(0, (view.X - Trade.Size.X) / 2), Math.Max(0, (view.Y - Trade.Size.Y) / 2 - 80));

        Salvage.Position = new Vector2(Math.Max(0, (view.X - Salvage.Size.X) / 2), Math.Max(0, (view.Y - Salvage.Size.Y) / 2 - 60));
        Tinkering.Position = new Vector2(Math.Max(0, (view.X - Tinkering.Size.X) / 2), Math.Max(0, (view.Y - Tinkering.Size.Y) / 2 - 40));

        _context.Model.Changed += MarkDirty;
        if (_bags is not null)
        {
            _bags.Icons = _context.Icons;
            _bags.SlotCount = () => _context.SideSlotCount;
            _bags.PackClicked += OnBagClicked;
            _bags.ItemDropped += OnBagDrop;
            _bags.PackMoved += OnPackMoved;
            _bags.IsSideItem = guid => _context.Model.Get(guid) is { } o && InventoryContext.IsSideItem(o);
            _bags.MainPackIcon = AcuiArt.MainPack();
        }
    }

    /// <summary>Puts the backpack just above the bag bar, right edges lined up (when there is a bag bar).</summary>
    public void PlaceBackpack()
    {
        if (WindowPlaces.Has(Backpack) || _bags is null || !_bags.IsInsideTree() || !_bags.Visible) return;
        var bags = _bags.GetGlobalRect();
        if (bags.Size.Y <= 0) return;
        Backpack.Position = new Vector2(Math.Max(0, bags.End.X - Backpack.Size.X), Math.Max(0, bags.Position.Y - Backpack.Size.Y - 6));
    }

    private void OnPackMoved(uint guid, int slot) =>
        _context.Drop(guid, false, new DropTarget(_context.Model.PlayerGuid, SideSlot: slot), null);

    public override void _ExitTree()
    {
        _unbindClient?.Invoke();
        _unbindClient = null;
        _context.Model.Changed -= MarkDirty;
        if (_bags is null) return;
        _bags.PackClicked -= OnBagClicked;
        _bags.ItemDropped -= OnBagDrop;
        _bags.PackMoved -= OnPackMoved;
        _bags.SlotCount = null;
        _bags.IsSideItem = null;
        _bags.Icons = null;
    }

    /// <summary>Moves the vendor window off the open components drawer, when it covers it and there is room beside it.</summary>
    public void ClearOfComponents()
    {
        if (!Vendor.Visible || !Backpack.Components.IsVisibleInTree()) return;
        var drawer = Backpack.Components.GetGlobalRect().Grow(28); // and the tab on its edge
        if (!drawer.Intersects(Vendor.GetGlobalRect())) return;
        float left = drawer.Position.X - Vendor.Size.X;
        if (left >= 0) Vendor.Position = new Vector2(left, Vendor.Position.Y);
        else if (drawer.End.X + Vendor.Size.X <= _root.Size.X) Vendor.Position = new Vector2(drawer.End.X, Vendor.Position.Y);
    }

    private void MarkDirty() => _dirty = true;

    public void ToggleBackpack()
    {
        Backpack.Visible = !Backpack.Visible;
        if (Backpack.Visible) { Backpack.Refresh(); Backpack.MoveToFront(); }
    }

    public void TogglePaperdoll()
    {
        if (PaperdollKey is { } open) { open(); return; }
        Paperdoll.Visible = !Paperdoll.Visible;
        if (Paperdoll.Visible) { Paperdoll.Refresh(); Paperdoll.MoveToFront(); }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (_isTyping()) return;
        if (Keybinds.Matches(e, GameAction.OpenInventory)) ToggleBackpack();
        else if (Keybinds.Matches(e, GameAction.OpenPaperdoll)) TogglePaperdoll();
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("inventory");
        // Strength changes (buffs) move the burden meter without any inventory change: poll it.
        _sinceBurden += delta;
        if (_sinceBurden >= 1) { _sinceBurden = 0; UpdateBurden(); }
        if ((_sinceLevels += delta) >= 0.5) { _sinceLevels = 0; _context.WatchLevels(); }
        if (!_dirty) return;
        _dirty = false;
        Refresh();
    }

    private double _sinceLevels;

    private double _sinceBurden;

    private void UpdateBurden()
    {
        int burden = _context.Model.TotalBurden, capacity = _context.BurdenCapacity?.Invoke() ?? 0;
        _bags?.SetBurden(burden, capacity);
        BurdenChanged?.Invoke(burden, capacity);
    }

    /// <summary>Each burden reading (carried, capacity at 100%), for the HUD's readout.</summary>
    public event Action<int, int>? BurdenChanged;

    /// <summary>Redraws every window from the model (normally done for you after each change).</summary>
    public void Refresh()
    {
        if (Backpack.Visible) Backpack.Refresh();
        if (Paperdoll.Visible) Paperdoll.Refresh();
        if (Equipment.IsVisibleInTree()) Equipment.Refresh();
        var model = _context.Model;
        _bags?.SetPacks(model.SidePacks, model.PlayerGuid, model.FreeSlots, model.TotalFreeSlots, model.FreeSlots(model.PlayerGuid));
        UpdateBurden();
        SyncGroundWindows();
    }

    private void SyncGroundWindows()
    {
        var open = _context.Model.OpenContainers;
        foreach (uint gone in _ground.Keys.Where(g => open.All(o => o.Guid != g)).ToList())
        {
            _ground[gone].QueueFree();
            _ground.Remove(gone);
        }
        foreach (var container in open)
        {
            if (!_ground.TryGetValue(container.Guid, out var window))
            {
                window = new GroundContainerWindow(_context, container.Guid);
                _root.AddChild(window);
                // AC++ opens it at the middle of the screen, low; more than one step down and across.
                var view = _root.Size;
                window.Position = new Vector2(Math.Max(0, (view.X - window.Size.X) / 2 + 24 * _ground.Count), Math.Max(0, view.Y - window.Size.Y - 230 - 24 * _ground.Count));
                _ground[container.Guid] = window;
            }
            window.Refresh();
        }
    }

    private void OnBagClicked(uint container)
    {
        // A kit or mana stone picked up: the main pack stands in for you.
        if (container == _context.Model.PlayerGuid && _context.UseArmedOnSelf()) return;
        if (Backpack.Visible && Backpack.OpenContainer == container) Backpack.Visible = false;
        else { Backpack.Open(container); Backpack.MoveToFront(); }
    }

    private void OnBagDrop(uint item, uint container)
    {
        var target = new DropTarget(container, _context.Model.ItemsOf(container).Count);
        if (_context.CanDrop(item, target, null)) _context.Drop(item, false, target, null);
    }

    /// <summary>
    /// A full-window target that only listens while something is being dragged: letting go over
    /// the world (not over a window or the HUD) drops the item at the player's feet.
    /// </summary>
    private partial class WorldDropZone : Control
    {
        private readonly InventoryContext _context;

        public WorldDropZone(InventoryContext context)
        {
            _context = context;
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        public override void _Notification(int what)
        {
            if (what == NotificationDragBegin)
                MouseFilter = InventoryContext.ReadDrag(GetViewport().GuiGetDragData()) is null ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            else if (what == NotificationDragEnd)
                MouseFilter = MouseFilterEnum.Ignore;
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data) =>
            InventoryContext.ReadDrag(data) is { } drag && _context.CanDrop(drag.Guid, new DropTarget(World: true), null);

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (InventoryContext.ReadDrag(data) is not { } drag) return;
            if (!_context.TryGive(drag.Guid, drag.Split)) _context.Drop(drag.Guid, drag.Split, new DropTarget(World: true), null);
        }
    }
}
