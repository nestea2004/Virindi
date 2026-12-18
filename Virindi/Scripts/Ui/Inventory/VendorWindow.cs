using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The vendor window, WoW merchant style, opened when the server sends a vendor's shop
/// (ApproachVendor). Buy: the vendor's stock as slots with prices; click adds one to the cart
/// (Shift: five), the cart lists amounts and the total, Buy sends it. Sell: drop items, a whole
/// side pack, or the main pack onto the sell box (only what this vendor buys goes in; packs and
/// what you wear stay), or right-click items in your packs while the window is open; Sell sends
/// the lot. The server answers with a fresh shop, which refreshes everything.
/// </summary>
public partial class VendorWindow : InventoryPanel
{
    private const int Columns = 7, SlotSize = 40;

    private readonly InventoryContext _context;
    private readonly TabContainer _tabs;
    private readonly GridContainer _stock;
    private readonly VBoxContainer _cartRows;
    private readonly Label _cartTotal, _sellTotal, _note, _sellHint;
    private readonly Button _buy, _sell;
    private readonly GridContainer _sellGrid;
    private readonly Dictionary<uint, int> _cart = new();
    private readonly List<uint> _selling = new();

    public VendorWindow(InventoryContext context) : base("Vendor")
    {
        _context = context;
        Visible = false;
        CustomMinimumSize = new Vector2(Columns * (SlotSize + 4) + 40, 0);

        _note = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0, 0) };
        _note.AddThemeFontSizeOverride("font_size", 12);
        _note.AddThemeColorOverride("font_color", Palette.TextDim);
        Body.AddChild(_note);

        _tabs = new TabContainer { TabFocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 380) };
        Body.AddChild(_tabs);

        // Buy: the stock, then the cart.
        var buy = Page("Buy");
        var stockScroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 190), SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        buy.AddChild(stockScroll);
        _stock = new GridContainer { Columns = Columns };
        _stock.AddThemeConstantOverride("h_separation", 4);
        _stock.AddThemeConstantOverride("v_separation", 2);
        stockScroll.AddChild(_stock);
        buy.AddChild(AcuiArt.Heading("Cart", out _, 14));
        var cartScroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 90), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        buy.AddChild(cartScroll);
        _cartRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cartRows.AddThemeConstantOverride("separation", 2);
        cartScroll.AddChild(_cartRows);
        var buyRow = new HBoxContainer();
        buy.AddChild(buyRow);
        _cartTotal = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        buyRow.AddChild(_cartTotal);
        buyRow.AddChild(Button("Clear", () => { _cart.Clear(); ShowCart(); }));
        _buy = Button("Buy", Buy);
        buyRow.AddChild(_buy);

        // Sell: a drop box of items, then the total.
        var sell = Page("Sell");
        _sellHint = new Label
        {
            Text = "Drag items or whole bags here, or right-click items in your packs.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _sellHint.AddThemeFontSizeOverride("font_size", 12);
        _sellHint.AddThemeColorOverride("font_color", Palette.TextDim);
        sell.AddChild(_sellHint);
        var drop = new SellBox(this) { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 250) };
        drop.AddThemeStyleboxOverride("panel", AcuiArt.Inset(6));
        sell.AddChild(drop);
        var sellScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Pass };
        drop.AddChild(sellScroll);
        _sellGrid = new GridContainer { Columns = Columns, MouseFilter = MouseFilterEnum.Pass };
        _sellGrid.AddThemeConstantOverride("h_separation", 4);
        _sellGrid.AddThemeConstantOverride("v_separation", 2);
        sellScroll.AddChild(_sellGrid);
        var sellRow = new HBoxContainer();
        sell.AddChild(sellRow);
        _sellTotal = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        sellRow.AddChild(_sellTotal);
        sellRow.AddChild(Button("Clear", () => { _selling.Clear(); ShowSelling(); }));
        _sell = Button("Sell", Sell);
        sellRow.AddChild(_sell);

        Closed += () => { _cart.Clear(); _selling.Clear(); Shop = null; ClosedByPlayer?.Invoke(); };
    }

    /// <summary>The shop on show; null when closed.</summary>
    public VendorInfo? Shop { get; private set; }

    /// <summary>Send a purchase: vendor, (amount, item) list, currency.</summary>
    public Action<uint, IReadOnlyList<(uint, uint)>, uint>? BuyAction { get; set; }

    /// <summary>Send a sale: vendor, (amount, item) list.</summary>
    public Action<uint, IReadOnlyList<(uint, uint)>>? SellAction { get; set; }

    /// <summary>The window was closed with its close button.</summary>
    public event Action? ClosedByPlayer;

    /// <summary>Shows a vendor's shop (first open or a refresh after a deal).</summary>
    public void ShowShop(VendorInfo shop, string? vendorName)
    {
        bool fresh = Shop?.Guid != shop.Guid;
        Shop = shop;
        if (fresh) { _cart.Clear(); _selling.Clear(); _tabs.CurrentTab = 0; }
        Title = vendorName is { Length: > 0 } ? vendorName : "Vendor";
        // Keep only cart lines still in stock and sale items still carried.
        foreach (uint guid in _cart.Keys.Where(g => shop.Items.All(i => i.Item.Guid != g)).ToList()) _cart.Remove(guid);
        _selling.RemoveAll(g => !_context.Model.IsCarried(g));

        string buys = BuysText(shop.BuysTypes);
        _note.Text = $"Buys {buys}{(shop.MaxValue > 0 ? $" worth up to {shop.MaxValue:N0}" : "")}{(shop.BuysMagic ? "" : ", no magic items")}. "
            + $"Pays {shop.BuyRate:P0} of value, sells at {shop.SellRate:P0}.";

        foreach (var child in _stock.GetChildren()) { _stock.RemoveChild(child); child.QueueFree(); }
        foreach (var entry in shop.Items) _stock.AddChild(StockCell(entry));
        ShowCart();
        ShowSelling();
        Visible = true;
        MoveToFront();
    }

    public void Close() => OnClosePressed();

    /// <summary>The player's pyreals (or the vendor's alternate currency).</summary>
    public long Money()
    {
        if (Shop is { UsesAlternateCurrency: true } s)
            return _context.Model.AllCarried().Where(o => o.WeenieClassId == s.CurrencyWcid).Sum(o => (long)(o.Details.StackSize ?? 1));
        return _context.Model.AllCarried().Where(o => o.Type.HasFlag(ItemType.Money)).Sum(o => (long)(o.Details.Value ?? 0));
    }

    private string CurrencyName => Shop is { UsesAlternateCurrency: true } s && s.CurrencyName != "" ? s.CurrencyName : "pyreals";

    // ---- buying ----

    private Control StockCell(VendorItem entry)
    {
        var cell = new VBoxContainer { CustomMinimumSize = new Vector2(SlotSize, 0) };
        cell.AddThemeConstantOverride("separation", 0);
        var slot = new VendorSlot(_context, SlotSize, entry.Stock < 0 ? "" : $"{entry.Stock}")
        {
            Clicked = shift => AddToCart(entry, shift ? 5 : 1),
            Hint = $"{entry.Item.Name}\n{Shop!.BuyCost(entry.Item, 1):N0} {CurrencyName} each" + (entry.Stock >= 0 ? $", {entry.Stock} left" : "") + "\nClick to add to the cart (Shift: 5).",
        };
        slot.SetItem(entry.Item);
        cell.AddChild(slot);
        var price = new Label { Text = Short(Shop.BuyCost(entry.Item, 1)), HorizontalAlignment = HorizontalAlignment.Center };
        price.AddThemeFontSizeOverride("font_size", 10);
        price.AddThemeColorOverride("font_color", Palette.Gold);
        cell.AddChild(price);
        return cell;
    }

    private void AddToCart(VendorItem entry, int amount)
    {
        int have = _cart.GetValueOrDefault(entry.Item.Guid);
        int max = entry.Stock < 0 ? 1000 : entry.Stock;
        _cart[entry.Item.Guid] = Math.Clamp(have + amount, 1, Math.Max(1, max));
        ShowCart();
    }

    private void ShowCart()
    {
        foreach (var child in _cartRows.GetChildren()) { _cartRows.RemoveChild(child); child.QueueFree(); }
        long total = 0;
        if (Shop is not { } shop) return;
        foreach (var (guid, amount) in _cart)
        {
            if (shop.Items.FirstOrDefault(i => i.Item.Guid == guid) is not { } entry) continue;
            long cost = shop.BuyCost(entry.Item, amount);
            total += cost;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var name = new Label { Text = entry.Item.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
            row.AddChild(name);
            var spin = new SpinBox { MinValue = 1, MaxValue = entry.Stock < 0 ? 1000 : Math.Max(1, entry.Stock), Value = amount, CustomMinimumSize = new Vector2(80, 0), SelectAllOnFocus = true };
            spin.ValueChanged += v => { _cart[guid] = (int)v; Callable.From(ShowCart).CallDeferred(); };
            row.AddChild(spin);
            var price = new Label { Text = $"{cost:N0}", CustomMinimumSize = new Vector2(70, 0), HorizontalAlignment = HorizontalAlignment.Right };
            price.AddThemeColorOverride("font_color", Palette.Gold);
            row.AddChild(price);
            row.AddChild(Button("x", () => { _cart.Remove(guid); ShowCart(); }, small: true));
            _cartRows.AddChild(row);
        }
        long money = Money();
        _cartTotal.Text = _cart.Count == 0 ? $"You have {money:N0} {CurrencyName}." : $"Total {total:N0} of your {money:N0} {CurrencyName}";
        _cartTotal.AddThemeColorOverride("font_color", total > money ? new Color(1f, 0.45f, 0.4f) : Palette.Text);
        _buy.Disabled = _cart.Count == 0 || total > money;
    }

    private void Buy()
    {
        if (Shop is not { } shop || _cart.Count == 0) return;
        BuyAction?.Invoke(shop.Guid, _cart.Select(kv => ((uint)kv.Value, kv.Key)).ToList(), shop.CurrencyWcid);
        _cart.Clear();
        ShowCart();
    }

    // ---- selling ----

    /// <summary>
    /// Adds <paramref name="guid"/> to the sale: an item this vendor buys, or every such item in a
    /// pack (the main pack's own items for the player). Returns how many went in.
    /// </summary>
    public int AddToSale(uint guid)
    {
        if (Shop is not { } shop) return 0;
        var model = _context.Model;
        IEnumerable<WorldObject> items;
        if (guid == model.PlayerGuid) items = model.ItemsOf(guid);
        else if (model.Get(guid) is { } o && o.Type.HasFlag(ItemType.Container)) items = model.ItemsOf(guid);
        else items = model.Get(guid) is { } one ? [one] : [];

        int added = 0, refused = 0;
        foreach (var item in items)
        {
            if (_selling.Contains(item.Guid) || !model.IsCarried(item.Guid) || item.Details.CurrentWieldedLocation != EquipMask.None) continue;
            if (item.Type.HasFlag(ItemType.Container) || InventoryContext.IsSideItem(item)) continue;
            if (!shop.Buys(item)) { refused++; continue; }
            _selling.Add(item.Guid);
            added++;
        }
        _tabs.CurrentTab = 1;
        _sellHint.Text = refused > 0
            ? $"{added} added. {refused} this vendor won't buy were left out."
            : "Drag items or whole bags here, or right-click items in your packs.";
        ShowSelling();
        return added;
    }

    public bool CanSell(uint guid) =>
        Shop is not null && (guid == _context.Model.PlayerGuid || _context.Model.IsCarried(guid));

    private void ShowSelling()
    {
        foreach (var child in _sellGrid.GetChildren()) { _sellGrid.RemoveChild(child); child.QueueFree(); }
        long total = 0;
        foreach (uint guid in _selling)
        {
            if (_context.Model.Get(guid) is not { } item || Shop is not { } shop) continue;
            long value = shop.SellValue(item);
            total += value;
            var slot = new VendorSlot(_context, SlotSize, "")
            {
                Clicked = _ => { _selling.Remove(guid); ShowSelling(); },
                Hint = $"{item.Name}: {value:N0} {CurrencyName}\nClick to take it back out.",
            };
            slot.SetItem(item);
            _sellGrid.AddChild(slot);
        }
        _sellTotal.Text = _selling.Count == 0 ? "Nothing to sell yet." : $"{_selling.Count} item{(_selling.Count == 1 ? "" : "s")} for {total:N0} {CurrencyName}";
        _sell.Disabled = _selling.Count == 0;
    }

    private void Sell()
    {
        if (Shop is not { } shop || _selling.Count == 0) return;
        var items = _selling.Select(g => ((uint)(_context.Model.Get(g)?.Details.StackSize ?? 1), g)).ToList();
        SellAction?.Invoke(shop.Guid, items);
        _selling.Clear();
        ShowSelling();
    }

    // ---- bits ----

    private VBoxContainer Page(string name)
    {
        var page = new VBoxContainer { Name = name };
        page.AddThemeConstantOverride("separation", 6);
        _tabs.AddChild(page);
        return page;
    }

    private static Button Button(string text, Action act, bool small = false)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = small ? new Vector2(24, 24) : new Vector2(64, 30) };
        if (small) b.AddThemeFontSizeOverride("font_size", 12);
        b.Pressed += act;
        return b;
    }

    private static string Short(long n) => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}m" : n >= 10_000 ? $"{n / 1000.0:0.#}k" : $"{n:N0}";

    private static string BuysText(ItemType types)
    {
        var names = new List<string>();
        foreach (var (flag, name) in new[]
        {
            (ItemType.MeleeWeapon, "weapons"), (ItemType.MissileWeapon, "missile weapons"), (ItemType.Caster, "casters"),
            (ItemType.Armor, "armor"), (ItemType.Clothing, "clothing"), (ItemType.Jewelry, "jewelry"), (ItemType.Food, "food"),
            (ItemType.Gem, "gems"), (ItemType.SpellComponents, "components"), (ItemType.ManaStone, "mana stones"),
            (ItemType.Writable, "books and scrolls"), (ItemType.Key, "keys"), (ItemType.Misc, "misc items"),
            (ItemType.TinkeringMaterial, "salvage"), (ItemType.PromissoryNote, "trade notes"),
        })
            if ((types & flag) != 0) names.Add(name);
        return names.Count == 0 ? "nothing" : names.Count > 6 ? "most things" : string.Join(", ", names);
    }

    /// <summary>A slot that only shows an item and answers clicks (no dragging, no dropping, no use).</summary>
    private sealed partial class VendorSlot : ItemSlot
    {
        public VendorSlot(InventoryContext context, int size, string count) : base(context, default, size, "")
        {
            _stockText = count;
        }

        private readonly string _stockText;
        public Action<bool>? Clicked { get; init; }
        /// <summary>Unused for now: the item card shows on hover; kept so callers read clearly.</summary>
        public string Hint { get; init; } = "";

        public override void _Ready()
        {
            if (_stockText != "")
            {
                var stock = new Label { Text = _stockText, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, MouseFilter = MouseFilterEnum.Ignore };
                stock.AddThemeFontSizeOverride("font_size", 10);
                stock.AddThemeColorOverride("font_outline_color", Colors.Black);
                stock.AddThemeConstantOverride("outline_size", 3);
                stock.Position = new Vector2(3, 1);
                AddChild(stock);
            }
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b)
            {
                Clicked?.Invoke(b.ShiftPressed);
                AcceptEvent();
            }
            else base._GuiInput(e); // right-click still inspects
        }

        public override Variant _GetDragData(Vector2 atPosition) => default;
        public override bool _CanDropData(Vector2 atPosition, Variant data) => false;
    }

    /// <summary>The sell box: takes items and packs dragged from the inventory or the bag bar.</summary>
    private sealed partial class SellBox(VendorWindow window) : PanelContainer
    {
        public override bool _CanDropData(Vector2 atPosition, Variant data) =>
            InventoryContext.ReadDrag(data) is { } drag && window.CanSell(drag.Guid);

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (InventoryContext.ReadDrag(data) is { } drag) window.AddToSale(drag.Guid);
        }
    }
}
