using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The vendor window, built as AC++'s (ACUI layouts/windows/vendor): no title bar, the tab row
/// (Items, Buying, Selling) is its head; under it the page's controls and one row of 21 slots in
/// a list_box with the chain scrollbar along its foot. Opened when the server sends a vendor's
/// shop (ApproachVendor).
/// <list type="bullet">
/// <item>Items: the stock in the category picked from the drop-down. Click an item to see its
/// price; set how many with the slider or the box under the drop-down (vaults: how many to take
/// out); Buy buys that many, Add to List puts that many on the Buying list; a
/// double click buys one.</item>
/// <item>Buying: the list, each slot showing its amount. Buy buys the selected line, Buy All the
/// list; Clear Item and Clear List take lines off.</item>
/// <item>Selling: drop items, a whole side pack or the main pack anywhere on the window (only what
/// this vendor buys goes in; packs and what you wear stay), or right-click items in your packs
/// while it is open. Sell sells the selected item, Sell All the list; a double click takes one off.</item>
/// </list>
/// The server answers each deal with a fresh shop, which refreshes everything.
/// </summary>
public partial class VendorWindow : FramelessWindow
{
    // Places, from the window's top left (vendor/*.json at 100%): 924 by 212, 4 of frame.
    private const int Width = 924, Height = 212, Head = 36, BoxLeft = 18, BoxTop = 132, BoxWidth = 888, BoxHeight = 62, Shown = 21;

    private enum Page { Items, Buying, Selling }

    private readonly InventoryContext _context;
    private readonly Tabs _tabs;
    private readonly ItemGrid _slots;
    private readonly Control _itemsPage, _listPage;
    private readonly OptionButton _category;
    private readonly Label _itemName, _note, _vendorName;
    private readonly RichTextLabel _price, _line1, _line2;
    private readonly Button _buy, _addToList, _clearItem, _clearList, _act, _actAll;
    private readonly Dictionary<uint, int> _cart = new();
    private readonly List<uint> _selling = new();
    private readonly List<ItemType> _categories = new();
    private List<WorldObject> _shown = new();
    private Page _page;
    private uint _selected;
    private readonly SpinBox _quantity;
    private readonly HSlider _quantitySlider;
    private uint _quantityFor;
    private bool _syncing;

    public VendorWindow(InventoryContext context)
    {
        _context = context;
        Name = "Vendor";
        Visible = false;
        Layout(new Vector2(Width, Height), new Vector2(887, 11));

        _tabs = new Tabs(this) { Position = Vector2.Zero, Size = new Vector2(Width - 60, Head + 10) };
        AddChild(_tabs);
        // Virindi's own: the vendor's name, at the right of the tab row before Close.
        _vendorName = PackArt.Text("", PackArt.Bold, 16, PackArt.Name, shadow: 1);
        _vendorName.HorizontalAlignment = HorizontalAlignment.Right;
        _vendorName.Position = new Vector2(300, 13);
        _vendorName.Size = new Vector2(879 - 300, 21);
        _vendorName.ClipText = true;
        _vendorName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(_vendorName);

        // Items: the category drop-down, the selected item's name and price, Buy and Add to List.
        _itemsPage = new Control { MouseFilter = MouseFilterEnum.Ignore, Size = new Vector2(Width, Height) };
        AddChild(_itemsPage);
        _category = CategoryDrop();
        _category.Position = new Vector2(18, 52);
        _category.Size = new Vector2(190, 32);
        _category.ItemSelected += _ => { _selected = 0; ShowSlots(); };
        _itemsPage.AddChild(_category);
        // How many: a box to type in and a slider beside it (the retail client's quantity control).
        _quantity = new SpinBox { MinValue = 1, MaxValue = 1, Step = 1, Rounded = true, Value = 1, TooltipText = "How many to buy (or take out)" };
        _quantity.Position = new Vector2(18, 92);
        _quantity.Size = new Vector2(84, 30);
        _quantity.ValueChanged += v => QuantityChanged(v, fromSlider: false);
        _itemsPage.AddChild(_quantity);
        _quantitySlider = new HSlider { MinValue = 1, MaxValue = 1, Step = 1, Rounded = true, Value = 1, FocusMode = FocusModeEnum.None, TooltipText = "Drag for how many" };
        _quantitySlider.Position = new Vector2(110, 96);
        _quantitySlider.Size = new Vector2(98, 22);
        _quantitySlider.ValueChanged += v => QuantityChanged(v, fromSlider: true);
        _itemsPage.AddChild(_quantitySlider);
        _itemName = PackArt.Text("", PackArt.Bold, 15, PackArt.Highlight);
        _itemName.HorizontalAlignment = HorizontalAlignment.Center;
        _itemName.Position = new Vector2(222, 51);
        _itemName.Size = new Vector2(557, 17);
        _itemName.ClipText = true;
        _itemsPage.AddChild(_itemName);
        _price = Line(new Rect2(222, 80, 557, 17), HorizontalAlignment.Center);
        _itemsPage.AddChild(_price);
        // Virindi's own: what this vendor buys and its rates, dim, in the room under the price.
        _note = PackArt.Text("", PackArt.Regular, 13, PackArt.Dim);
        _note.HorizontalAlignment = HorizontalAlignment.Center;
        _note.Position = new Vector2(222, 103);
        _note.Size = new Vector2(557, 17);
        _note.ClipText = true;
        _itemsPage.AddChild(_note);
        _buy = Button(_itemsPage, "Buy", new Rect2(793, 52, 113, 32), BuySelected);
        _addToList = Button(_itemsPage, "Add to List", new Rect2(793, 90, 113, 32), AddSelectedToList);

        // Buying and Selling: Clear Item and Clear List at the left, two lines, the deal's buttons at the right.
        _listPage = new Control { MouseFilter = MouseFilterEnum.Ignore, Size = new Vector2(Width, Height), Visible = false };
        AddChild(_listPage);
        _clearItem = Button(_listPage, "Clear Item", new Rect2(18, 52, 120, 32), ClearItem);
        _clearList = Button(_listPage, "Clear List", new Rect2(18, 90, 120, 32), ClearList);
        _act = Button(_listPage, "Buy", new Rect2(786, 52, 120, 32), Act);
        _actAll = Button(_listPage, "Buy All", new Rect2(786, 90, 120, 32), ActAll);
        _line1 = Line(new Rect2(222, 67, 550, 17), HorizontalAlignment.Right);
        _line2 = Line(new Rect2(222, 92, 550, 17), HorizontalAlignment.Right);
        _listPage.AddChild(_line1);
        _listPage.AddChild(_line2);

        // The slot box: 21 slots of 40, one every 42, from 4, 4 inside it.
        _slots = new ItemGrid(context, Shown, 1, across: true) { MakeSlot = () => new VendorSlot(this), Position = new Vector2(BoxLeft + 4, BoxTop + 4) };
        _slots.Size = new Vector2(BoxWidth - 8, BoxHeight - 4);
        AddChild(_slots);

        Closed += () => { _cart.Clear(); _selling.Clear(); _context.RaiseOfferedChanged(); Shop = null; ClosedByPlayer?.Invoke(); };
    }

    /// <summary>The shop on show; null when closed.</summary>
    public VendorInfo? Shop { get; private set; }

    /// <summary>The vendor's name (shown at the right of the tab row).</summary>
    public string Title => _vendorName.Text;

    /// <summary>Send a purchase: vendor, (amount, item) list, currency.</summary>
    public Action<uint, IReadOnlyList<(uint, uint)>, uint>? BuyAction { get; set; }

    /// <summary>Send a sale: vendor, (amount, item) list.</summary>
    public Action<uint, IReadOnlyList<(uint, uint)>>? SellAction { get; set; }

    /// <summary>The window was closed with its close button.</summary>
    public event Action? ClosedByPlayer;

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, Head);
        PackArt.DrawListBox(this, new Rect2(BoxLeft, BoxTop, BoxWidth, BoxHeight));
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    /// <summary>Shows a vendor's shop (first open or a refresh after a deal).</summary>
    public void ShowShop(VendorInfo shop, string? vendorName)
    {
        bool fresh = Shop?.Guid != shop.Guid;
        Shop = shop;
        if (fresh) { _cart.Clear(); _selling.Clear(); _context.RaiseOfferedChanged(); _selected = 0; SetPage(Page.Items, refresh: false); }
        _vendorName.Text = vendorName is { Length: > 0 } ? vendorName : "Vendor";
        // Keep only list lines still in stock and sale items still carried.
        foreach (uint guid in _cart.Keys.Where(g => shop.Items.All(i => i.Item.Guid != g)).ToList()) _cart.Remove(guid);
        if (_selling.RemoveAll(g => !_context.Model.IsCarried(g)) > 0) _context.RaiseOfferedChanged();

        string buys = BuysText(shop.BuysTypes);
        _note.Text = $"Buys {buys}{(shop.MaxValue > 0 ? $" worth up to {shop.MaxValue:N0}" : "")}{(shop.BuysMagic ? "" : ", no magic items")}. "
            + $"Pays {shop.BuyRate:P0} of value, sells at {shop.SellRate:P0}.";
        _note.TooltipText = _note.Text;
        FillCategories(shop);
        Refresh();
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

    private bool OtherCurrency => Shop is { UsesAlternateCurrency: true };

    private string CurrencyName => Shop is { UsesAlternateCurrency: true } s && s.CurrencyName != "" ? s.CurrencyName : "Pyreals";

    // ---- pages ----

    private void SetPage(Page page, bool refresh = true)
    {
        if (_page != page) _selected = 0;
        _page = page;
        _itemsPage.Visible = page == Page.Items;
        _listPage.Visible = page != Page.Items;
        _act.Text = page == Page.Selling ? "Sell" : "Buy";
        _actAll.Text = page == Page.Selling ? "Sell All" : "Buy All";
        _tabs.QueueRedraw();
        if (refresh) Refresh();
    }

    private void Refresh()
    {
        ShowSlots();
        ShowText();
    }

    /// <summary>Fills the slot row from the page: the stock in the category, the list to buy, or the list to sell.</summary>
    private void ShowSlots()
    {
        var shop = Shop;
        if (shop is null) { _shown = new(); _slots.Fill(0, _ => null); return; }
        var counts = new List<string?>();
        switch (_page)
        {
            case Page.Items:
                var type = _category.Selected is int c and > 0 && c - 1 < _categories.Count ? _categories[c - 1] : ItemType.None;
                var stock = shop.Items.Where(i => type == ItemType.None || (i.Item.Type & type) != 0).ToList();
                _shown = stock.Select(i => i.Item).ToList();
                counts = stock.Select(i => i.Stock >= 0 ? ItemSlot.CountText(i.Stock) : null).ToList();
                break;
            case Page.Buying:
                var lines = _cart.Where(kv => shop.Items.Any(i => i.Item.Guid == kv.Key)).ToList();
                _shown = lines.Select(kv => shop.Items.First(i => i.Item.Guid == kv.Key).Item).ToList();
                counts = lines.Select(kv => (string?)ItemSlot.CountText(kv.Value)).ToList();
                break;
            case Page.Selling:
                _shown = _selling.Select(g => _context.Model.Get(g)).OfType<WorldObject>().ToList();
                counts = _shown.Select(_ => (string?)null).ToList();
                break;
        }
        if (_shown.All(o => o.Guid != _selected)) _selected = 0;
        // As many slots as the row shows, empty ones after the items.
        _slots.Fill(Math.Max(Shown, _shown.Count), i => i < _shown.Count ? _shown[i] : null);
        for (int i = 0; i < _slots.Slots.Count; i++)
        {
            var slot = _slots.Slots[i];
            slot.CountOverride = i < counts.Count ? counts[i] ?? (_page == Page.Selling ? null : "") : null;
            slot.Selected = slot.Item is { } item && item.Guid == _selected;
        }
        ShowText();
    }

    private void ShowText()
    {
        if (Shop is not { } shop) return;
        long money = Money();
        if (_page == Page.Items)
        {
            var item = _shown.FirstOrDefault(o => o.Guid == _selected);
            _itemName.Text = item?.Name ?? "";
            ShowQuantity(item);
            int n = Quantity();
            long cost = item is null ? 0 : shop.BuyCost(item, n);
            string what = n == 1 ? "This item costs" : $"{Num(n)} cost";
            if (item is null) _price.Text = "";
            else if (OtherCurrency)
                _price.Text = $"{what} {Num(cost)} {CurrencyName}. You have {Num(money)} {CurrencyName}.";
            else _price.Text = $"{(n == 1 ? "costs" : $"{Num(n)} cost")} {Num(cost)}p (you have {Num(money)}p)";
            _price.Text = Align(_price.Text, "center");
            _buy.Disabled = item is null || cost > money;
            _addToList.Disabled = item is null;
            return;
        }
        bool buying = _page == Page.Buying;
        int count;
        long worth;
        if (buying)
        {
            count = _cart.Values.Sum();
            worth = _cart.Sum(kv => shop.Items.FirstOrDefault(i => i.Item.Guid == kv.Key) is { } e ? shop.BuyCost(e.Item, kv.Value) : 0);
        }
        else
        {
            count = _selling.Count;
            worth = _selling.Sum(g => _context.Model.Get(g) is { } o ? shop.SellValue(o) : 0);
        }
        string currency = buying ? CurrencyName : "Pyreals";
        _line1.Text = Align($"{(buying ? "Buying" : "Selling")} {Num(count)} item{(count == 1 ? "" : "s")} worth {Num(worth)} {currency}.", "right");
        _line2.Text = Align($"You have {Num(buying ? money : PyrealsCarried())} {currency}.", "right");
        bool any = buying ? _cart.Count > 0 : _selling.Count > 0;
        _clearItem.Disabled = _selected == 0;
        _clearList.Disabled = !any;
        _act.Disabled = _selected == 0 || (buying && SelectedLineCost() > money);
        _actAll.Disabled = !any || (buying && worth > money);
    }

    private long PyrealsCarried() =>
        _context.Model.AllCarried().Where(o => o.Type.HasFlag(ItemType.Money)).Sum(o => (long)(o.Details.Value ?? 0));

    private long SelectedLineCost() =>
        Shop is { } shop && _cart.TryGetValue(_selected, out int n) && shop.Items.FirstOrDefault(i => i.Item.Guid == _selected) is { } e ? shop.BuyCost(e.Item, n) : 0;

    // ---- actions ----

    /// <summary>How many the quantity box says.</summary>
    private int Quantity() => Math.Max(1, (int)Math.Round(_quantity.Value));

    /// <summary>Sets the quantity range for the selected item: back to one when another item is picked.</summary>
    private void ShowQuantity(WorldObject? item)
    {
        int max = item is null || Entry(item.Guid) is not { } entry ? 1
            : VendorQuantity.Max(entry.Stock, item.Name, item.Details.MaxStackSize);
        bool fresh = _quantityFor != (item?.Guid ?? 0);
        _quantityFor = item?.Guid ?? 0;
        _syncing = true;
        _quantity.MaxValue = _quantitySlider.MaxValue = max;
        double value = fresh ? 1 : Math.Clamp(_quantity.Value, 1, max);
        _quantity.Value = _quantitySlider.Value = value;
        _quantity.Editable = _quantitySlider.Editable = item is not null && max > 1;
        _syncing = false;
    }

    private void QuantityChanged(double value, bool fromSlider)
    {
        if (_syncing) return;
        _syncing = true;
        if (fromSlider) _quantity.Value = value; else _quantitySlider.Value = value;
        _syncing = false;
        ShowText();
    }

    private VendorItem? Entry(uint guid) => Shop?.Items.FirstOrDefault(i => i.Item.Guid == guid);

    private void BuySelected()
    {
        if (Shop is not { } shop || Entry(_selected) is not { } entry) return;
        int amount = entry.Stock < 0 ? Quantity() : Math.Min(entry.Stock, Quantity());
        if (amount > 0) BuyAction?.Invoke(shop.Guid, [((uint)amount, entry.Item.Guid)], shop.CurrencyWcid);
    }

    private void AddSelectedToList()
    {
        if (Entry(_selected) is not { } entry) return;
        int have = _cart.GetValueOrDefault(entry.Item.Guid);
        int max = entry.Stock < 0 ? 1000 : entry.Stock;
        _cart[entry.Item.Guid] = Math.Clamp(have + Quantity(), 1, Math.Max(1, max));
        ShowText();
    }

    /// <summary>Puts a refill on the Buying list, each at its amount, and shows the list.</summary>
    public void ListToBuy(IReadOnlyList<(WorldObject Item, int Amount)> items)
    {
        if (Shop is null) return;
        foreach (var (item, amount) in items) _cart[item.Guid] = amount;
        SetPage(Page.Buying);
        MoveToFront();
    }

    private void ClearItem()
    {
        if (_page == Page.Buying) _cart.Remove(_selected);
        else { _selling.Remove(_selected); _context.RaiseOfferedChanged(); }
        _selected = 0;
        ShowSlots();
    }

    private void ClearList()
    {
        if (_page == Page.Buying) _cart.Clear();
        else { _selling.Clear(); _context.RaiseOfferedChanged(); }
        _selected = 0;
        ShowSlots();
    }

    /// <summary>Buy or Sell: the selected line only.</summary>
    private void Act()
    {
        if (Shop is not { } shop || _selected == 0) return;
        if (_page == Page.Buying)
        {
            if (!_cart.TryGetValue(_selected, out int n)) return;
            BuyAction?.Invoke(shop.Guid, [((uint)n, _selected)], shop.CurrencyWcid);
            _cart.Remove(_selected);
        }
        else
        {
            SellAction?.Invoke(shop.Guid, [((uint)(_context.Model.Get(_selected)?.Details.StackSize ?? 1), _selected)]);
            _selling.Remove(_selected);
            _context.RaiseOfferedChanged();
        }
        _selected = 0;
        ShowSlots();
    }

    /// <summary>Buy All or Sell All: the whole list.</summary>
    private void ActAll()
    {
        if (Shop is not { } shop) return;
        if (_page == Page.Buying)
        {
            if (_cart.Count == 0) return;
            BuyAction?.Invoke(shop.Guid, _cart.Select(kv => ((uint)kv.Value, kv.Key)).ToList(), shop.CurrencyWcid);
            _cart.Clear();
        }
        else
        {
            if (_selling.Count == 0) return;
            SellAction?.Invoke(shop.Guid, _selling.Select(g => ((uint)(_context.Model.Get(g)?.Details.StackSize ?? 1), g)).ToList());
            _selling.Clear();
            _context.RaiseOfferedChanged();
        }
        _selected = 0;
        ShowSlots();
    }

    private void Clicked(ItemSlot slot)
    {
        if (slot.Item is not { } item) return;
        _selected = item.Guid;
        foreach (var s in _slots.Slots) s.Selected = s.Item?.Guid == _selected;
        ShowText();
    }

    private void DoubleClicked(ItemSlot slot)
    {
        if (slot.Item is not { } item) return;
        _selected = item.Guid;
        switch (_page)
        {
            case Page.Items: BuySelected(); break;
            case Page.Buying: Act(); break;
            case Page.Selling: ClearItem(); break;
        }
    }

    /// <summary>Sets how many, as typing in the box would (previews).</summary>
    public void SetQuantity(int amount) => _quantity.Value = amount;

    /// <summary>Selects the <paramref name="index"/>th slot of the row, as a click would (previews).</summary>
    public void SelectSlot(int index)
    {
        if (index >= 0 && index < _slots.Slots.Count && _slots.Slots[index].Visible) Clicked(_slots.Slots[index]);
    }

    /// <summary>Puts the <paramref name="index"/>th item in stock on the Buying list <paramref name="amount"/> times (previews).</summary>
    public void AddToList(int index, int amount)
    {
        if (Shop is not { } shop || index < 0 || index >= shop.Items.Count) return;
        var guid = shop.Items[index].Item.Guid;
        _cart[guid] = _cart.GetValueOrDefault(guid) + amount;
        ShowSlots();
    }

    /// <summary>Shows a tab: 0 Items, 1 Buying, 2 Selling.</summary>
    public void ShowPage(int page) => SetPage((Page)Math.Clamp(page, 0, 2));

    // ---- selling ----

    /// <summary>
    /// Adds <paramref name="guid"/> to the sale: an item this vendor buys, or every such item in a
    /// pack (the main pack's own items for the player). Returns how many went in.
    /// </summary>
    /// <summary>The item is in the sell list (marked in your packs).</summary>
    public bool IsSelling(uint guid) => _selling.Contains(guid);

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
            _context.RaiseOfferedChanged();
            added++;
        }
        if (refused > 0) _context.Notice?.Invoke($"{refused} item{(refused == 1 ? "" : "s")} this vendor won't buy were left out.");
        SetPage(Page.Selling);
        return added;
    }

    public bool CanSell(uint guid) =>
        Shop is not null && (guid == _context.Model.PlayerGuid || _context.Model.IsCarried(guid));

    public override bool _CanDropData(Vector2 atPosition, Variant data) =>
        InventoryContext.ReadDrag(data) is { } drag && CanSell(drag.Guid);

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (InventoryContext.ReadDrag(data) is { } drag) AddToSale(drag.Guid);
    }

    // ---- bits ----

    private static string Num(long n) => $"[color=#79D279]{n:N0}[/color]";

    private static string Align(string text, string how) => text.Length == 0 ? "" : $"[{how}]{text}[/{how}]";

    /// <summary>A line of body text whose numbers show in green (Quattrocento 15, ink).</summary>
    private static RichTextLabel Line(Rect2 at, HorizontalAlignment align)
    {
        var line = new RichTextLabel
        {
            BbcodeEnabled = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.Off, MouseFilter = MouseFilterEnum.Ignore,
            Position = at.Position - new Vector2(0, 2), Size = at.Size + new Vector2(0, 4), ClipContents = false, HorizontalAlignment = align,
        };
        line.AddThemeFontOverride("normal_font", PackArt.Regular);
        line.AddThemeFontSizeOverride("normal_font_size", 15);
        line.AddThemeColorOverride("default_color", PackArt.Ink);
        line.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        return line;
    }

    private static Button Button(Control page, string text, Rect2 at, Action act)
    {
        var b = PackArt.RedButton(text, at.Size);
        b.Position = at.Position;
        b.Pressed += act;
        page.AddChild(b);
        return b;
    }

    /// <summary>The category drop-down: drop_green, its text centred, Quattrocento 15 with a faint shadow.</summary>
    private static OptionButton CategoryDrop()
    {
        var drop = new OptionButton { FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Center, ClipText = true, FitToLongestItem = false };
        drop.AddThemeStyleboxOverride("normal", AcuiArt.Nine("drop_green_ready", 8, 0, 32, 0));
        drop.AddThemeStyleboxOverride("hover", AcuiArt.Nine("drop_green_hover", 8, 0, 32, 0));
        drop.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("drop_green_open", 8, 0, 32, 0));
        drop.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("drop_green_open", 8, 0, 32, 0));
        drop.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        // The arrow is the piece's own.
        drop.AddThemeIconOverride("arrow", new ImageTexture());
        drop.AddThemeFontOverride("font", PackArt.Regular);
        drop.AddThemeFontSizeOverride("font_size", 15);
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            drop.AddThemeColorOverride(name, PackArt.Ink);
        drop.AddThemeConstantOverride("outline_size", 0);
        var list = drop.GetPopup();
        list.AddThemeStyleboxOverride("panel", AcuiArt.Nine("drop_green_list", 4));
        list.AddThemeStyleboxOverride("hover", AcuiArt.Nine("drop_green_row_hover", 6, 2, 6, 2));
        list.AddThemeFontOverride("font", PackArt.Regular);
        list.AddThemeFontSizeOverride("font_size", 15);
        list.AddThemeColorOverride("font_color", PackArt.Ink);
        list.AddThemeColorOverride("font_hover_color", PackArt.Ink);
        // Rows 28 high (the drop list's), no radio marks: the shown category is the drop-down's text.
        list.AddThemeConstantOverride("v_separation", 10);
        list.AddThemeIconOverride("radio_checked", new ImageTexture());
        list.AddThemeIconOverride("radio_unchecked", new ImageTexture());
        list.AddThemeColorOverride("font_separator_color", PackArt.Ink);
        list.MaxSize = new Vector2I(0, 18 * 28 + 16); // up to 18 rows show, the rest scroll
        return drop;
    }

    private static readonly (ItemType Type, string Name)[] CategoryNames =
    {
        (ItemType.MeleeWeapon, "Melee Weapons"), (ItemType.MissileWeapon, "Missile Weapons"), (ItemType.Caster, "Casters"),
        (ItemType.Armor, "Armor"), (ItemType.Clothing, "Clothing"), (ItemType.Jewelry, "Jewelry"), (ItemType.Food, "Food"),
        (ItemType.Gem, "Gems"), (ItemType.SpellComponents, "Spell Components"), (ItemType.ManaStone, "Mana Stones"),
        (ItemType.Writable, "Books, Paper"), (ItemType.Key, "Keys"), (ItemType.Container, "Containers"),
        (ItemType.TinkeringMaterial, "Salvage"), (ItemType.TinkeringTool, "Tinkering Tools"), (ItemType.PromissoryNote, "Trade Notes"),
        (ItemType.Misc, "Miscellaneous"),
    };

    /// <summary>The drop-down's rows: every item first (Virindi's own), then each category the vendor has in stock.</summary>
    private void FillCategories(VendorInfo shop)
    {
        var picked = _category.Selected > 0 && _category.Selected - 1 < _categories.Count ? _categories[_category.Selected - 1] : ItemType.None;
        _categories.Clear();
        _category.Clear();
        _category.AddItem("All Items");
        foreach (var (type, name) in CategoryNames)
        {
            if (!shop.Items.Any(i => (i.Item.Type & type) != 0)) continue;
            _categories.Add(type);
            _category.AddItem(name);
        }
        int index = _categories.IndexOf(picked);
        _category.Select(index < 0 ? 0 : index + 1);
    }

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

    /// <summary>
    /// The tab row: tab_section pieces from 4 across, 12 down, 34 high (the selected one 35), each
    /// its text plus 32 wide; Quattrocento Bold 18, dim, the selected one in title gold; the
    /// tab_line under them, open under the selected tab.
    /// </summary>
    private sealed partial class Tabs(VendorWindow window) : Control
    {
        private static readonly string[] Names = { "Items", "Buying", "Selling" };
        private int _hover = -1;

        public override void _Ready() => MouseFilter = MouseFilterEnum.Pass;

        private Rect2 TabRect(int index)
        {
            float x = 4;
            for (int i = 0; i < index; i++) x += Width(i);
            return new Rect2(x, 12, Width(index), index == (int)window._page ? 35 : 34);
        }

        /// <summary>AC++'s tab widths (its text plus 32 in its own measure).</summary>
        private static readonly float[] Widths = { 74, 87, 85 };

        private static float Width(int index) => Widths[index];

        public override void _Draw()
        {
            int selected = (int)window._page;
            for (int i = 0; i < Names.Length; i++)
                if (i != selected) AcuiArt.Nine(i == _hover ? "tab_section_hover" : "tab_section_ready", 0).Draw(GetCanvasItem(), TabRect(i));
            // The line along the head's foot, open under the selected tab.
            var tab = TabRect(selected);
            if (AcuiArt.Get("tab_line") is not null)
            {
                var box = AcuiArt.Nine("tab_line", 0);
                float inner = window.Size.X - 8;
                if (tab.Position.X + 4 > 4) box.Draw(GetCanvasItem(), new Rect2(4, 42, tab.Position.X + 4 - 4, 4));
                box.Draw(GetCanvasItem(), new Rect2(tab.End.X - 4, 42, 4 + inner - (tab.End.X - 4), 4));
            }
            AcuiArt.Nine("tab_section_selected", 0).Draw(GetCanvasItem(), tab);
            for (int i = 0; i < Names.Length; i++)
            {
                var r = TabRect(i);
                var colour = i == selected ? PackArt.Name : PackArt.Dim;
                var font = PackArt.Bold;
                float w = font.GetStringSize(Names[i], HorizontalAlignment.Left, -1, 18).X;
                float baseline = Mathf.Round(20 + (21 - (font.GetAscent(18) + font.GetDescent(18))) / 2 + font.GetAscent(18));
                var at = new Vector2(Mathf.Round(r.Position.X + (r.Size.X - w) / 2), baseline);
                DrawString(font, at + new Vector2(0, 1), Names[i], HorizontalAlignment.Left, -1, 18, Colors.Black);
                DrawString(font, at, Names[i], HorizontalAlignment.Left, -1, 18, colour);
            }
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseMotion m)
            {
                int over = -1;
                for (int i = 0; i < Names.Length; i++) if (TabRect(i).HasPoint(m.Position)) over = i;
                if (over != _hover) { _hover = over; QueueRedraw(); }
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b)
            {
                for (int i = 0; i < Names.Length; i++)
                    if (TabRect(i).HasPoint(b.Position)) { window.SetPage((Page)i); AcceptEvent(); return; }
            }
        }

        public override void _Notification(int what)
        {
            if (what == NotificationMouseExit && _hover != -1) { _hover = -1; QueueRedraw(); }
        }
    }

    /// <summary>A slot that shows an item and answers clicks: no dragging; drops go to the Selling list; right-click examines.</summary>
    private sealed partial class VendorSlot(VendorWindow window) : ItemSlot(window._context, default, PackArt.Slot)
    {
        protected override bool MarksOffered => false; // everything in the sell box is offered
        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b)
            {
                if (b.DoubleClick) window.DoubleClicked(this);
                else window.Clicked(this);
                AcceptEvent();
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } r && Item is { } item)
            {
                window._context.Inspect(item, window: !r.ShiftPressed);
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition) => default;
        public override bool _CanDropData(Vector2 atPosition, Variant data) => window._CanDropData(atPosition, data);
        public override void _DropData(Vector2 atPosition, Variant data) => window._DropData(atPosition, data);
    }
}
