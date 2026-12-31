using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>
/// Development view ("-- --inventory-preview"): the backpack, paperdoll, a chest and the bag bar
/// filled with sample items using real dat icons. No login; moves apply to the local model, so
/// drag and drop can be tried by hand. A few items have made-up appraisals for their tooltips.
/// Extra args: "--open-pack" (show the first side pack), "--tooltip N" (hover the Nth slot of
/// the backpack grid), "--tooltip-slot Name" (hover a paperdoll slot, e.g. Neck), "--drag N"
/// (start dragging the Nth backpack item, to see which slots light up), "--vendor buy|list|sell" (a shop on its
/// Items, Buying or Selling tab).
/// </summary>
public partial class InventoryPreview : Node
{
    private const uint Player = 0x50000001, Chest = 0x7A9B4010;

    private readonly Main _main;

    public InventoryPreview(Main main)
    {
        _main = main;
        Name = "InventoryPreview";
    }

    public override void _Ready()
    {
        var backdrop = new CanvasLayer { Layer = -1 };
        AddChild(backdrop);
        var sky = new ColorRect { Color = new Color(0.16f, 0.20f, 0.24f) };
        sky.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        backdrop.AddChild(sky);

        var hud = new CanvasLayer { Layer = 1 };
        AddChild(hud);
        var hudRoot = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        hudRoot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hud.AddChild(hudRoot);
        var bags = new BagBar();
        bags.AnchorLeft = bags.AnchorRight = bags.AnchorTop = bags.AnchorBottom = 1;
        bags.OffsetLeft = bags.OffsetRight = -16;
        bags.OffsetTop = bags.OffsetBottom = -16 - QuickBar.Height - 6; // the quick bar sits under the bags
        bags.GrowHorizontal = bags.GrowVertical = Control.GrowDirection.Begin;
        hudRoot.AddChild(bags);

        var model = SampleInventory();
        var ui = new InventoryUi(model, new LocalActions(model), _main.Dats is null ? null : new ItemIcons(_main.Dats), bags);
        var spells = _main.Dats is null ? null : Virindi.Ui.Combat.SpellData.For(_main.Dats);
        var appraisals = SampleAppraisals(model, name => spells?.Table?.Spells.Values.FirstOrDefault(s => s.Name == name)?.Id ?? 0);
        ui.Context.Appraisal = guid => appraisals.GetValueOrDefault(guid);
        // Two maxed things, one in the pack and one worn.
        foreach (var o in model.AllCarried().Where(o => o.Name is "Battle Axe" or "Longsword"))
            (appraisals[o.Guid].Ints[Prop.Int.ItemMaxLevel], appraisals[o.Guid].Int64s[ItemLevel.BaseXp], appraisals[o.Guid].Int64s[ItemLevel.TotalXp]) = (5, 1000, 31_000);
        ui.Context.SpellName = id => spells?.Spell(id)?.Name;
        ui.Context.Wielder = new SampleWielder();
        ui.Context.BurdenCapacity = () => Burden.Capacity(20); // a weakling, so the meter shows something
        // "--components": the drawer open, with a few components carried and wanted.
        if (OS.GetCmdlineUserArgs().Contains("--components") && _main.Dats is { } files)
        {
            var drawer = ui.Backpack.Components;
            drawer.Known = AcClient.Core.Dat.Spells.SpellComponents.Load(files.Portal);
            var keep = new DesiredComponents();
            foreach (var (wcid, n) in new (uint, int)[] { (691, 10), (8897, 25), (20631, 1500), (37155, 4), (43350, 5) }) keep.Set(wcid, n);
            drawer.Levels = () => keep.Levels;
            drawer.Keep = (wcid, n) => { keep.Set(wcid, n); GD.Print($"KEEP {wcid} {n}"); };
            drawer.Visible = true;
        }
        AddChild(ui);

        // The quick bar with a few shortcuts from the sample packs (kept locally: no server here).
        var shortcuts = new AcClient.Core.World.Combat.Shortcuts();
        var carried = model.MainPack.Take(5).ToList();
        shortcuts.Reset(carried.Select((o, i) => new AcClient.Core.World.Combat.Shortcuts.Entry(i == 4 ? 9 : i, o.Guid, 0, 0)));
        var quick = new QuickBar(ui.Context, shortcuts,
            (index, item) => shortcuts.Set(new AcClient.Core.World.Combat.Shortcuts.Entry(index, item, 0, 0)), index => shortcuts.Clear(index));
        quick.AnchorLeft = quick.AnchorRight = quick.AnchorTop = quick.AnchorBottom = 1;
        quick.OffsetLeft = quick.OffsetRight = -16;
        quick.OffsetTop = quick.OffsetBottom = -16;
        quick.GrowHorizontal = quick.GrowVertical = Control.GrowDirection.Begin;
        hudRoot.AddChild(quick);

        Callable.From(() =>
        {
            var view = GetViewport().GetVisibleRect().Size;
            if (OS.GetCmdlineUserArgs().Contains("--bars-only")) return; // dev: just the bag bar and quick bar
            ui.ToggleBackpack();
            ui.TogglePaperdoll();
            ui.PlaceBackpack();
            if (OS.GetCmdlineUserArgs().Contains("--components")) { ui.Paperdoll.Visible = false; model.CloseContainer(Chest); }
            ui.Paperdoll.Position = new Vector2(ui.Backpack.Position.X - ui.Paperdoll.Size.X - 16, 40);
            // "--open-pack" shows the first side pack instead of the main pack.
            if (OS.GetCmdlineUserArgs().Contains("--open-pack") && model.SidePacks.Count > 0) ui.Backpack.Open(model.SidePacks[0].Guid);
        }).CallDeferred();

        // Hovers and drags need the windows laid out: a few frames in.
        var timer = GetTree().CreateTimer(0.6);
        timer.Timeout += () =>
        {
            if (Arg("--tooltip") is { } n && int.TryParse(n, out int index) && ui.Backpack.GridSlot(index) is { } slot) ui.Context.Hover(slot);
            // "--stack": the Stack button pressed.
            if (OS.GetCmdlineUserArgs().Contains("--lone-shortcut")) { shortcuts.Clear(1); shortcuts.Clear(2); shortcuts.Clear(3); }
            if (OS.GetCmdlineUserArgs().Contains("--stack")) ui.Backpack.StackItems();
            // "--sort value|name|level": the Sort button pressed.
            if (Arg("--sort") is { } by)
            {
                GameSettings.Current.BagSort = by == "name" ? BagSort.Name : by == "level" ? BagSort.Level : by == "unsorted" ? BagSort.Unsorted : BagSort.Value;
                if (by == "level") // the answers come in a little later, as from a server
                    ui.Context.RequestAppraisal = guid => GetTree().CreateTimer(0.3).Timeout += () =>
                    {
                        if (appraisals.ContainsKey(guid)) return;
                        var a = new ItemAppraisal { Guid = guid, Success = true };
                        if (model.Get(guid)?.Name is "Battle Axe") (a.Ints[158], a.Ints[160]) = (7, 150);
                        if (model.Get(guid)?.Name is "Scale Coat") (a.Ints[270], a.Ints[272]) = (7, 180);
                        appraisals[guid] = a;
                    };
                ui.Backpack.SortBag();
            }
            // "--pick N": backpack slot N clicked once, to see it marked as the selected item.
            if (Arg("--pick") is { } pk && int.TryParse(pk, out int picked) && ui.Backpack.GridSlot(picked) is { } chosen)
            {
                ui.Context.Clicked(chosen);
                // The selected item's frame, its mana 62% full; "--take N" sets its slider.
                var frame = new SelectedItemFrame(ui.Context) { Position = new Vector2(298, 86) };
                frame.AskMana = guid => { GD.Print($"MANA asked {guid:X8}"); if (model.Get(guid)?.Details.IsStackable != true) frame.SetMana(guid, 0.62f); };
                hudRoot.AddChild(frame);
                if (Arg("--take") is { } take)
                {
                    ui.Context.SplitAmount = int.Parse(take);
                    if (Arg("--take-to") is { } to && ui.Backpack.GridSlot(int.Parse(to)) is { } into && chosen.Item is { } from)
                        GetTree().CreateTimer(0.5).Timeout += () => into._DropData(default, InventoryContext.DragData(from.Guid, false));
                }
            }
            // "--equip N": backpack slot N right-clicked, which inspects it, then Shift + right-clicked, to see it put on.
            if (Arg("--equip") is { } eq && int.TryParse(eq, out int equipAt) && ui.Backpack.GridSlot(equipAt) is { Item: { } toWear } wearFrom)
            {
                ui.Context.InspectRequested += (guid, window) => GD.Print($"equip: {model.Get(guid)?.Name} inspected, {(window ? "in the window" : "in chat only")}");
                wearFrom._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
                wearFrom._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, ShiftPressed = true });
                GD.Print($"equip: {toWear.Name} is on {toWear.Details.CurrentWieldedLocation}");
            }
            if (Arg("--tooltip-slot") is { } name && ui.Paperdoll.SlotNamed(name) is { } worn) ui.Context.Hover(worn);
            if (OS.GetCmdlineUserArgs().Contains("--components-all")) ui.Backpack.Components.ShowAll();
            if (Arg("--vendor") is { } page)
            {
                // A made-up shop stocked with copies of the sample items.
                var stock = new List<VendorItem>();
                uint id = 0x7A000001;
                if (OS.GetCmdlineUserArgs().Contains("--components"))
                    foreach (var k in ui.Backpack.Components.Known.Where(k => k.Wcid is 691 or 8897 or 20631))
                    {
                        var sold = new WorldObject(id++) { Name = k.Name, Type = ItemType.SpellComponents, WeenieClassId = k.Wcid };
                        (sold.Details.IconId, sold.Details.Value) = (k.Icon, 20);
                        stock.Add(new(-1, sold));
                    }
                foreach (var original in model.AllCarried().Where(o => !o.Type.HasFlag(ItemType.Container)).Take(12))
                {
                    var copy = new WorldObject(id++) { Name = original.Name, Type = original.Type, WeenieClassId = original.WeenieClassId };
                    copy.Details.IconId = original.Details.IconId;
                    copy.Details.Value = Math.Max(5, original.Details.Value ?? 10);
                    stock.Add(new(stock.Count % 3 == 0 ? 10 : -1, copy));
                }
                var shop = new VendorInfo(0x7A000000, ItemType.Armor | ItemType.Clothing | ItemType.Jewelry | ItemType.Misc | ItemType.Food | ItemType.Gem | ItemType.MeleeWeapon,
                    0, 100000, true, 0.6f, 1.4f, 0, 0, "", stock);
                ui.Vendor.ShowShop(shop, "Fispur Ansel the Grocer");
                if (page == "refill")
                {
                    ui.ClearOfComponents();
                    Refill(ui);
                }
                else ui.Vendor.Position = new Vector2(40, 40);
                // "buy": an item picked; "list": a few on the Buying list; "sell": the main pack on the Selling list.
                if (page == "buy") ui.Vendor.SelectSlot(1);
                if (page == "buy" && Arg("--qty") is { } q && int.TryParse(q, out int qty)) ui.Vendor.SetQuantity(qty);
                if (page == "list") { ui.Vendor.AddToList(0, 3); ui.Vendor.AddToList(2, 1); ui.Vendor.AddToList(5, 2); ui.Vendor.ShowPage(1); ui.Vendor.SelectSlot(1); }
                if (page == "sell") ui.Vendor.AddToSale(Player);
                // "offer": two backpack items on the Selling list, to see them marked in the pack.
                if (page == "offer")
                    foreach (int i in new[] { 0, 2 })
                        if (ui.Backpack.GridSlot(i) is { Item: { } offered }) ui.Vendor.AddToSale(offered.Guid);
            }
            if (Arg("--drag") is { } d && int.TryParse(d, out int drag) && ui.Backpack.GridSlot(drag) is { Item: { } item } source)
                source.ForceDrag(InventoryContext.DragData(item.Guid, false), new Control());
            // "--split N": Shift-drop the stack in backpack slot N on the ground, to see the amount box.
            if (Arg("--split") is { } sp && int.TryParse(sp, out int splitAt) && ui.Backpack.GridSlot(splitAt) is { Item: { } stack })
                ui.Context.Drop(stack.Guid, split: true, new DropTarget(World: true), null);
            // "--salvage": the Ust open with three items and a part bag in it.
            if (OS.GetCmdlineUserArgs().Contains("--salvage"))
            {
                ui.Context.Notice = text => GD.Print(text);
                ui.Salvage.Salvage = (ust, items) => GD.Print($"Salvage {items.Count} items");
                var things = model.MainPack.ToList();
                var materials = new (uint Material, float Work, ushort Units)[] { (75, 5, 0), (75, 7, 0), (60, 6, 0), (75, 6.5f, 45) };
                for (int i = 0; i < materials.Length; i++)
                {
                    (things[i].Details.MaterialType, things[i].Details.Workmanship) = (materials[i].Material, materials[i].Work);
                    if (materials[i].Units == 0) continue;
                    things[i].Type = ItemType.TinkeringMaterial;
                    things[i].Details.Structure = materials[i].Units;
                }
                ui.Context.SalvageRequested!(things[4]);
                for (int i = 0; i < materials.Length; i++) ui.Salvage.Offer(things[i].Guid);
                ui.Salvage.Offer(things[7].Guid); // refused: no material
            }
            // "--tinker N": the crafting question for a bag of iron on the axe, at N percent (67 when not given).
            if (Arg("--tinker") is { } chance && model.AllCarried().FirstOrDefault(o => o.Name == "Battle Axe") is { } axe)
            {
                var bag = model.MainPack.First(o => o.Guid != axe.Guid);
                (bag.Name, bag.Type, bag.Details.MaterialType, bag.Details.Workmanship, bag.Details.Structure) = ("Salvaged Iron", ItemType.TinkeringMaterial, 61, 7.5f, 100);
                if (appraisals.TryGetValue(axe.Guid, out var a)) a.Ints[Prop.Int.NumTimesTinkered] = 3;
                string extra = Arg("--tinker-note") ?? "";
                ui.Tinkering.Answer = (q, yes) => GD.Print($"tinker answer: {(yes ? "yes" : "no")}");
                ui.Tinkering.Show(new AcClient.Core.World.Interaction.ServerQuestion(AcClient.Core.World.Interaction.QuestionKind.Craft, 1,
                    $"You determine that you have a {(chance.StartsWith("--") ? "67" : chance)} percent chance to succeed. {extra}".Trim(), bag.Guid, axe.Guid));
            }
            // "--armed N": backpack slot N made a salvage bag and picked up to use, the ring at (700, 420).
            if (Arg("--armed") is { } ar && int.TryParse(ar, out int armedAt) && ui.Backpack.GridSlot(armedAt) is { Item: { } toArm })
            {
                (toArm.Name, toArm.Type, toArm.Details.MaterialType) = ("Salvaged Iron", ItemType.TinkeringMaterial, 61);
                var layer = new CanvasLayer { Layer = 120 };
                layer.AddChild(new ArmedCursor(ui.Context) { At = new Vector2(700, 420) });
                AddChild(layer);
                ui.Context.Arm(toArm);
            }
            // "--book read" or "--book write": a made-up journal.
            if (Arg("--book") is { } how) AddBook(how == "write");
            // "--trade": a trade with a made-up partner: two of yours in, one of theirs, and they have accepted.
            if (OS.GetCmdlineUserArgs().Contains("--trade"))
            {
                const uint partner = 0x50000099;
                var others = new System.Collections.Generic.Dictionary<uint, WorldObject>
                {
                    [partner] = new WorldObject(partner) { Name = "Trading Partner" },
                    [0x80009001] = new WorldObject(0x80009001) { Name = "Sapphire", Type = ItemType.Gem },
                };
                others[0x80009001].Details.IconId = 0x0600105A;
                ui.Trade.Find = g => others.TryGetValue(g, out var o) ? o : null;
                ui.Trade.AddItem = g => ui.Trade.Session.Apply(new(AcClient.Core.Automation.MagTools.Items.TradeEventKind.ItemAdded, 0, g, 1), Player);
                var session = ui.Trade.Session;
                session.Apply(new(AcClient.Core.Automation.MagTools.Items.TradeEventKind.Registered, partner, Player), Player);
                foreach (int i in new[] { 0, 2 })
                    if (ui.Backpack.GridSlot(i) is { Item: { } offered }) ui.Trade.Offer(offered.Guid);
                session.Apply(new(AcClient.Core.Automation.MagTools.Items.TradeEventKind.ItemAdded, 0, 0x80009001, 2), Player);
                session.Apply(new(AcClient.Core.Automation.MagTools.Items.TradeEventKind.Accepted, partner), Player);
            }
            // "--shot file.png": save one frame after a moment and quit (to look at a layout).
            if (Arg("--shot") is { } file)
                GetTree().CreateTimer(2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        };
    }

    /// <summary>"--vendor refill": types an amount in the drawer, then presses its Refill, with the mouse and keys.</summary>
    private async void Refill(InventoryUi ui)
    {
        var drawer = ui.Backpack.Components;
        async System.Threading.Tasks.Task Click(Control c)
        {
            var at = c.GetGlobalRect().GetCenter();
            GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, inLocalCoords: true);
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at }, inLocalCoords: true);
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        }
        await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        await Click(drawer.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().First());
        foreach (var key in new[] { Key.Key3, Key.Key0, Key.Enter })
            GetViewport().PushInput(new InputEventKey { Keycode = key, Unicode = key == Key.Enter ? 0 : (long)key, Pressed = true });
        await Click(drawer.FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.Text == "Refill"));
    }

    internal static PlayerInventory SampleInventory()
    {
        var model = new PlayerInventory { PlayerGuid = Player };
        uint next = 0x80000001;
        WorldObject Make(string name, ItemType type, uint icon, int value, int burden, Action<ItemDetails>? more = null)
        {
            var o = new WorldObject(next++) { Name = name, Type = type, WeenieClassId = name == "Mana Potion" ? 377 : next };
            o.Details.IconId = icon;
            o.Details.Value = value;
            o.Details.Burden = burden;
            more?.Invoke(o.Details);
            model.Track(o);
            return o;
        }

        var main = new List<ContentEntry>();
        void Carry(WorldObject o, ContainerType type = ContainerType.NonContainer) { o.ContainerId = Player; main.Add(new(o.Guid, type)); }

        Carry(Make("Mana Potion", ItemType.Food, 0x06001012, 60, 15, d => { d.StackSize = 12; d.MaxStackSize = 100; d.PluralName = "Mana Potions"; }));
        if (OS.GetCmdlineUserArgs().Contains("--part-stacks"))
            foreach (int n in new[] { 70, 31, 9 })
                Carry(Make("Mana Potion", ItemType.Food, 0x06001012, 5 * n, n, d => { d.StackSize = n; d.MaxStackSize = 100; d.PluralName = "Mana Potions"; }));
        Carry(Make("Apple", ItemType.Food, 0x06001049, 5, 2, d => { d.StackSize = 3; d.MaxStackSize = 100; d.PluralName = "Apples"; }));
        Carry(Make("Ruby", ItemType.Gem, 0x0600105A, 1250, 5));
        Carry(Make("Copper Key", ItemType.Key, 0x0600104D, 10, 5, d => { d.Structure = 5; d.MaxStructure = 5; }));
        Carry(Make("Gold Key", ItemType.Key, 0x0600105B, 25, 5));
        Carry(Make("Battle Axe", ItemType.MeleeWeapon, 0x060010BC, 800, 450, d => { d.ValidLocations = EquipMask.MeleeWeapon; d.UiEffects = UiEffects.Fire; d.Workmanship = 6; }));
        Carry(Make("Silver Necklace", ItemType.Jewelry, 0x06000FBE, 400, 30, d => { d.ValidLocations = EquipMask.NeckWear; d.UiEffects = UiEffects.Magical; d.IconUnderlayId = 0x060011F4; }));
        Carry(Make("Mug of Ale", ItemType.Food, 0x06001024, 3, 30));
        Carry(Make("Linen Shirt", ItemType.Clothing, 0x06001227, 30, 50));
        Carry(Make("Coin Pouch", ItemType.Money, 0x0600102C, 500, 0, d => { d.StackSize = 500; d.MaxStackSize = 25000; d.PluralName = "Pyreals"; }));
        // Covers three places: its comparison is the worn piece sharing the most of them (the hauberk, not the bracers).
        foreach (var (name, wcid, icon, count) in new[] { ("Platinum Scarab", 8897u, 0x060013E7u, 7), ("Prismatic Taper", 20631u, 0x060013E7u, 412), ("Lead Scarab", 691u, 0x060013E7u, 12) })
        {
            var comp = new WorldObject(next++) { Name = name, Type = ItemType.SpellComponents, WeenieClassId = wcid };
            (comp.Details.IconId, comp.Details.StackSize, comp.Details.MaxStackSize) = (icon, count, 1000);
            model.Track(comp);
            if (OS.GetCmdlineUserArgs().Contains("--components")) Carry(comp);
        }
        Carry(Make("Scale Coat", ItemType.Armor, 0x0600121A, 1200, 1100, d => d.ValidLocations = EquipMask.ChestArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor));

        var pack = Make("Leather Backpack", ItemType.Container, 0x0600127E, 250, 100, d => d.ItemsCapacity = 24);
        Carry(pack, ContainerType.Container);
        var satchel = Make("Satchel", ItemType.Container, 0x0600127E, 120, 60, d => d.ItemsCapacity = 24);
        Carry(satchel, ContainerType.Container);

        var worn = new List<EquippedEntry>();
        void Wear(WorldObject o, EquipMask at) { o.WielderId = Player; o.Details.CurrentWieldedLocation = at; o.Details.ValidLocations = at; worn.Add(new(o.Guid, at, 0)); }
        Wear(Make("Studded Hauberk", ItemType.Armor, 0x0600121A, 900, 900), EquipMask.ChestArmor | EquipMask.UpperArmArmor);
        Wear(Make("Helm", ItemType.Armor, 0x06000FD3, 300, 250), EquipMask.HeadWear);
        Wear(Make("Bracers", ItemType.Armor, 0x06000FAC, 200, 150), EquipMask.LowerArmArmor);
        Wear(Make("Leather Boots", ItemType.Armor, 0x06000FAE, 120, 200), EquipMask.FootWear);
        Wear(Make("Gauntlets", ItemType.Armor, 0x06000FAC, 220, 150), EquipMask.HandWear);
        Wear(Make("Round Shield", ItemType.Armor, 0x06000FE0, 330, 400), EquipMask.Shield);
        Wear(Make("Longsword", ItemType.MeleeWeapon, 0x060010DA, 700, 350, d => d.UiEffects = UiEffects.Frost), EquipMask.MeleeWeapon);

        model.Load(new InventoryList(main, worn));

        var inPack = new List<ContentEntry>();
        foreach (var (name, icon) in new[] { ("Scroll", 0x06001065u), ("Lantern", 0x0600105Fu), ("Felt Hat", 0x06001228u) })
        {
            var o = Make(name, ItemType.Misc, icon, 20, 10);
            o.ContainerId = pack.Guid;
            inPack.Add(new(o.Guid, ContainerType.NonContainer));
        }
        model.SetContents(pack.Guid, inPack);

        model.Track(new WorldObject(Chest) { Name = "Old Chest", Type = ItemType.Container });
        var loot = new List<ContentEntry>();
        foreach (var (name, icon) in new[] { ("Skull", 0x06001070u), ("Scimitar", 0x060010E6u), ("Old Tome", 0x060012D5u) })
        {
            var o = Make(name, ItemType.Misc, icon, 75, 40);
            o.ContainerId = Chest;
            loot.Add(new(o.Guid, ContainerType.NonContainer));
        }
        model.SetContents(Chest, loot);
        return model;
    }

    private void AddBook(bool write)
    {
        var books = new Virindi.Ui.Books.BookUi
        {
            Me = () => Player, NameOf = _ => "Traveller's Journal", IsCarried = _ => true,
            Send = make => GD.Print($"would send {make(1).Payload.Length} bytes"),
        };
        AddChild(books);
        string[] pages =
        [
            "Day one.\n\nThe road out of Holtburg is drier than I was promised. I have traded two apples for a map that shows only the road out of Holtburg.",
            "Day two.\n\nThe map was not wrong.", "",
        ];
        var w = new AcClient.Core.Net.PacketWriter().Write(0x80009100u).Write(10).Write(10).Write(1000).Write(pages.Length);
        foreach (string page in pages)
            w.Write(Player).WriteString16L("A Traveller").WriteString16L("").Write(0xFFFF0002u).Write(1u).Write(0u).WriteString16L(page);
        w.WriteString16L("If found, keep walking.").Write(Player).WriteString16L("A Traveller");
        var r = new AcClient.Core.Net.PacketReader(w.ToArray());
        books.State.Apply(AcClient.Core.World.Books.BookState.DataEvent, ref r);
        if (write) books.Window.StartWriting();
    }

    private static string? Arg(string name)
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Made-up appraisals for the axe, the necklace and the worn longsword and hauberk, as ACE would send them.</summary>
    internal static Dictionary<uint, ItemAppraisal> SampleAppraisals(PlayerInventory model, Func<string, uint> spell)
    {
        var result = new Dictionary<uint, ItemAppraisal>();
        WorldObject? Find(string name) => model.AllCarried().FirstOrDefault(o => o.Name == name);
        ItemAppraisal Add(WorldObject o, params (uint Key, int Value)[] ints)
        {
            var a = new ItemAppraisal { Guid = o.Guid, Success = true };
            foreach (var (k, v) in ints) a.Ints[k] = v;
            a.Ints[Prop.Int.Value] = o.Details.Value ?? 0;
            a.Ints[Prop.Int.EncumbranceVal] = o.Details.Burden ?? 0;
            result[o.Guid] = a;
            return a;
        }
        void Cast(ItemAppraisal a, params string[] names)
        {
            foreach (string name in names) if (spell(name) is uint id and not 0) a.Spells.Add(id);
        }

        if (Find("Battle Axe") is { } axe)
        {
            var a = Add(axe, (Prop.Int.ItemType, (int)ItemType.MeleeWeapon), (Prop.Int.WeaponType, 3), (Prop.Int.ItemWorkmanship, 6),
                (Prop.Int.MaterialType, 61), (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 300),
                (Prop.Int.ItemDifficulty, 180), (Prop.Int.ItemMaxMana, 900), (Prop.Int.ItemCurMana, 712), (Prop.Int.ItemSpellcraft, 220),
                (Prop.Int.GearCrit, 2), (Prop.Int.ImbuedEffect, 0x200));
            a.Floats[Prop.Float.WeaponDefense] = 1.15;
            a.Floats[Prop.Float.ManaRate] = -1.0 / 40;
            a.Strings[Prop.Str.ShortDesc] = "A heavy axe, its edge still warm from the forge.";
            Cast(a, "Major Heavy Weapon Aptitude", "Blood Drinker Self VI", "Blood Drinker VI");
            a.WithProfiles(weapon: new WeaponProfile(0x10, 45, 44, 38, 0.4, 1, 1, 0, 1.08));
        }
        if (Find("Longsword") is { } sword)
        {
            var a = Add(sword, (Prop.Int.ItemType, (int)ItemType.MeleeWeapon), (Prop.Int.WeaponType, 2), (Prop.Int.ItemWorkmanship, 4),
                (Prop.Int.MaterialType, 64), (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 150));
            a.Floats[Prop.Float.WeaponDefense] = 1.05;
            a.WithProfiles(weapon: new WeaponProfile(0x8, 35, 44, 24, 0.5, 1, 1, 0, 1.0));
        }
        if (Find("Silver Necklace") is { } necklace)
        {
            var a = Add(necklace, (Prop.Int.ItemType, (int)ItemType.Jewelry), (Prop.Int.ItemWorkmanship, 8), (Prop.Int.MaterialType, 63),
                (Prop.Int.ItemDifficulty, 250), (Prop.Int.ItemMaxMana, 1500), (Prop.Int.ItemCurMana, 1500), (Prop.Int.Attuned, 1),
                (Prop.Int.Bonded, 1), (Prop.Int.GearMaxHealth, 5));
            Cast(a, "Legendary Focus", "Epic Willpower", "Mana Renewal Self VI");
        }
        if (Find("Studded Hauberk") is { } hauberk)
        {
            var a = Add(hauberk, (Prop.Int.ItemType, (int)ItemType.Armor), (Prop.Int.ArmorLevel, 210), (AppraisalSheet.ClothingPriority, 0x0400 | 0x1000),
                (Prop.Int.ItemWorkmanship, 5), (Prop.Int.MaterialType, 52), (Prop.Int.EquipmentSetId, 16), (Prop.Int.WieldRequirements, 7),
                (Prop.Int.WieldDifficulty, 60));
            Cast(a, "Impenetrability VI");
            a.WithProfiles(armor: new ArmorProfile(1.2f, 1.0f, 0.8f, 0.6f, 0.6f, 0.6f, 0.5f, 0.4f));
        }
        return result;
    }

    /// <summary>A level 80 swordsman with weak magic: the axe's base Heavy Weapons 300 is out of reach.</summary>
    private sealed class SampleWielder : IWielderStats
    {
        public int Level => 80;
        public int Heritage => 1;
        public uint? Skill(uint id, bool buffed) => id switch { 44 => buffed ? 290u : 240u, 14 => 200u, _ => 100u };
        public uint? Attribute(int id, bool buffed) => 100;
        public uint? Vital(int id, bool buffed) => 200;
        public SkillTraining Training(uint id) => id is 44 or 14 ? SkillTraining.Trained : SkillTraining.Untrained;
    }

    /// <summary>Applies actions straight to the model, standing in for the server.</summary>
    internal sealed class LocalActions(PlayerInventory model) : IInventoryActions
    {
        public void MoveItem(uint item, uint container, int placement)
        {
            var o = model.Get(item);
            var type = o is not null && o.Type.HasFlag(ItemType.Container) ? ContainerType.Container : ContainerType.NonContainer;
            model.PutInContainer(item, container, placement, type);
        }

        public void Wield(uint item, EquipMask location) => model.Wield(item, location);
        public void Drop(uint item) => model.PutIn3D(item);
        public void Give(uint item, uint target, int amount) => GD.Print($"Give {amount} of 0x{item:X8} to 0x{target:X8}");
        public void Use(uint item) => GD.Print($"Use 0x{item:X8}");
        public void UseOn(uint item, uint target) => GD.Print($"Use 0x{item:X8} on 0x{target:X8}");
        public void SplitStack(uint stack, uint container, int placement, int amount) => GD.Print($"Split {amount} off 0x{stack:X8}");
        public void SplitToGround(uint stack, int amount) => GD.Print($"Drop {amount} off 0x{stack:X8}");

        public void MergeStacks(uint from, uint to, int amount)
        {
            var a = model.Get(from);
            var b = model.Get(to);
            if (a is null || b is null) return;
            model.UpdateInt(to, InventoryMessages.PropertyStackSize, (b.Details.StackSize ?? 1) + amount);
            int left = (a.Details.StackSize ?? 1) - amount;
            if (left <= 0) model.Remove(from);
            else model.UpdateInt(from, InventoryMessages.PropertyStackSize, left);
        }

        public void CloseContainer(uint container) => model.CloseContainer(container);
    }
}
