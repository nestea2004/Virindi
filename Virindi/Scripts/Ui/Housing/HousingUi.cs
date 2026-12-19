using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Housing;
using Godot;
using Virindi.Ui.Inventory;
using Virindi.Ui.Options;

namespace Virindi.Ui.Housing;

/// <summary>
/// The housing windows: My House (your house, its upkeep, who may come in, recall and abandon)
/// and the house sign window that opens when you use a covenant crystal (price, requirements,
/// Buy, or Pay upkeep at your own). Fed by the server's housing events.
/// </summary>
public partial class HousingUi : Node
{
    public HouseState State { get; } = new();
    public HouseWindow House { get; }
    public HouseSignWindow Sign { get; }

    /// <summary>Sends one housing action (built with the next action number).</summary>
    public Action<Func<uint, GameMessage>>? Send { get; set; }
    /// <summary>Everything carried: (guid, class id, stack size), for paying.</summary>
    public Func<IEnumerable<(uint Guid, uint Wcid, int Stack, int NoteValue)>>? Carried { get; set; }
    /// <summary>This character's guid.</summary>
    public Func<uint>? Me { get; set; }
    /// <summary>Where this character is on the world grid (metres); null when not outdoors.</summary>
    public Func<System.Numerics.Vector2?>? Where { get; set; }
    /// <summary>Where an indoor cell sits in its landblock (metres), from the dat files.</summary>
    public Func<uint, System.Numerics.Vector2?>? IndoorCell { get; set; }
    /// <summary>Shows a place on the world map: global x and y, a label, and the window to open beside; gives the map's left edge.</summary>
    public Func<float, float, string, Rect2, float>? ShowOnMap { get; set; }
    /// <summary>True while typing in chat (the H key doesn't toggle then).</summary>
    public Func<bool>? IsTyping { get; set; }

    public HousingUi()
    {
        Name = "Housing";
        House = new HouseWindow(this);
        Sign = new HouseSignWindow(this);
        State.Changed += () => { House.Refresh(); Sign.Refresh(); };
        State.ForSaleListed += type => House.Listed(type);
        State.ProfileShown += _ => Sign.ShowSign();
        State.DataArrived += () =>
        {
            if (!_wantGuests) return;
            _wantGuests = false;
            Send?.Invoke(HouseMessages.GuestList);
        };
        State.Stale += () => Callable.From(Ask).CallDeferred();
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Layer = 2 };
        AddChild(layer);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = MenuKit.Theme };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);
        root.AddChild(House);
        root.AddChild(Sign);
        var view = GetViewport().GetVisibleRect().Size;
        House.Position = new Vector2(Math.Max(0, (view.X - House.Size.X) / 2 - 260), Math.Max(0, (view.Y - House.Size.Y) / 2 - 40));
        Sign.Position = new Vector2(Math.Max(0, (view.X - Sign.Size.X) / 2 + 260), Math.Max(0, (view.Y - Sign.Size.Y) / 2 - 40));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed(Virindi.GameAction.OpenHousing) && IsTyping?.Invoke() != true)
        {
            Toggle();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Opens or closes My House (asking the server for the latest when it opens).</summary>
    public void Toggle()
    {
        House.Visible = !House.Visible;
        if (!House.Visible) return;
        House.MoveToFront();
        Ask();
    }

    private bool _wantGuests;

    /// <summary>
    /// Asks for the house, then its guest list once the server says there is a house (without
    /// one ACE answers the guest list with "You must own a house to use this command").
    /// </summary>
    public void Ask()
    {
        _wantGuests = true;
        Send?.Invoke(HouseMessages.Query);
    }

    internal void Do(Func<uint, GameMessage> action) => Send?.Invoke(action);

    internal uint MyGuid => Me?.Invoke() ?? 0;

    internal IReadOnlyList<HousePay.Line> Plan(IEnumerable<HousePayment> costs) =>
        HousePay.Plan(costs, Carried?.Invoke() ?? []);

    /// <summary>The usual wiring: housing events from the client, actions back to it.</summary>
    public static HousingUi ForClient(GameClient client, Func<bool>? isTyping = null)
    {
        var ui = new HousingUi
        {
            Send = make => client.SendAction(make),
            Me = () => client.Inventory.PlayerGuid,
            IsTyping = isTyping,
            Carried = () => client.Inventory.AllCarried().Select(o => (o.Guid, o.WeenieClassId, o.Details.StackSize ?? 1,
                o.Type.HasFlag(AcClient.Core.World.ItemType.PromissoryNote) ? o.Details.Value ?? 0 : 0)),
        };
        client.UnhandledMessage += m =>
        {
            if (m.Opcode != Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                var header = GameEventHeader.Read(ref r);
                uint type = (uint)header.Type;
                if (type is not (HouseState.ProfileEvent or HouseState.DataEvent or HouseState.StatusEvent or HouseState.AccessEvent
                    or HouseState.RentTimeEvent or HouseState.RentPaymentEvent or HouseState.TransactionEvent
                    or HouseState.AvailableEvent)) return;
                var bytes = r.Rest.ToArray();
                Callable.From(() =>
                {
                    var rr = new AcClient.Core.Net.PacketReader(bytes);
                    try { ui.State.Apply(type, ref rr); }
                    catch (System.IO.EndOfStreamException) { GD.PushWarning($"Housing event 0x{type:X4} was shorter than expected."); }
                }).CallDeferred();
            }
            catch (System.IO.EndOfStreamException) { }
        };
        return ui;
    }

    // ------------------------------------------------------------------ shared look

    internal static Label Line(string text, Color? colour = null, bool bold = false, int size = 15)
    {
        var l = MenuKit.Text(text, colour, bold, size);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        l.CustomMinimumSize = new Vector2(100, 0);
        return l;
    }

    internal static void Clear(Node box)
    {
        foreach (var c in box.GetChildren()) { box.RemoveChild(c); c.QueueFree(); }
    }

    /// <summary>The cost lines with what you carry of each: green when covered, amber when short.</summary>
    internal static void Costs(VBoxContainer box, IReadOnlyList<HousePay.Line> plan, bool showCarried)
    {
        foreach (var l in plan)
        {
            var row = new HBoxContainer();
            row.AddChild(Line("• " + HouseText.Cost(l.Payment), MenuKit.Ink));
            if (showCarried && l.Payment.Remaining > 0)
            {
                var have = MenuKit.Text($"you carry {l.Carried:N0}", l.Covered ? MenuKit.Value : MenuKit.Warning, size: 14);
                have.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(have);
            }
            box.AddChild(row);
        }
        if (plan.Count == 0) box.AddChild(Line("• Nothing", MenuKit.Muted));
    }
}

/// <summary>A housing window: the pack windows' frame, a title, and a column of contents.</summary>
public abstract partial class HousingWindow : FramelessWindow
{
    protected readonly HousingUi Ui;
    protected readonly Label Title;
    protected readonly VBoxContainer Body;
    /// <summary>The scrolling area <see cref="Body"/> is in.</summary>
    protected readonly ScrollContainer Scroll;

    protected HousingWindow(HousingUi ui, string title, Vector2 size)
    {
        Ui = ui;
        Visible = false;
        Layout(size, new Vector2(size.X - 37, 11));
        Title = PackArt.Text(title, PackArt.Bold, 16, PackArt.Name, shadow: 1);
        Title.Position = new Vector2(18, 11);
        Title.Size = new Vector2(size.X - 70, 21);
        Title.ClipText = true;
        AddChild(Title);
        var scroll = Scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Position = new Vector2(18, 48), Size = new Vector2(size.X - 36, size.Y - 66) };
        AddChild(scroll);
        Body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Body.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(Body);
    }

    public override void _Draw() => PackArt.DrawFramedBack(this, Size, 36);
    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    protected HBoxContainer Buttons(params (string Text, string Tip, Action Do, bool Enabled)[] buttons)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        foreach (var (text, tip, act, enabled) in buttons)
        {
            var b = MenuKit.Button(text, act);
            b.TooltipText = tip;
            b.Disabled = !enabled;
            row.AddChild(b);
        }
        return row;
    }

    public abstract void Refresh();
}

/// <summary>
/// My House: what you own, its upkeep, who may come in, and recall or abandon. Its second tab
/// looks up houses for sale (<see cref="ForSalePage"/>).
/// </summary>
public partial class HouseWindow : HousingWindow
{
    private LineEdit? _guestName;

    private readonly AcppTabRow _tabs;
    private readonly ForSalePage _forSale;

    public HouseWindow(HousingUi ui) : base(ui, "Housing", new Vector2(560, 620))
    {
        Name = "MyHouse";
        _tabs = new AcppTabRow { Position = new Vector2(18, 44), Size = new Vector2(Size.X - 36, 35) };
        _tabs.Add("My House");
        _tabs.Add("For Sale");
        _tabs.Clicked += ShowTab;
        AddChild(_tabs);
        Scroll.Position = new Vector2(18, 88);
        Scroll.Size = new Vector2(Size.X - 36, Size.Y - 106);
        _forSale = new ForSalePage(ui, this) { Visible = false, Position = Scroll.Position, Size = Scroll.Size };
        AddChild(_forSale);
    }

    /// <summary>Shows My House (0) or the houses for sale (1).</summary>
    public void ShowTab(int tab)
    {
        _tabs.Selected = tab;
        Scroll.Visible = tab == 0;
        _forSale.Visible = tab == 1;
        if (tab == 1) _forSale.Open(); else Refresh();
    }

    /// <summary>A list of houses for sale arrived.</summary>
    internal void Listed(HouseType type) => _forSale.Listed(type);

    public override void Refresh()
    {
        if (!Visible) return;
        string typed = _guestName?.Text ?? "";
        HousingUi.Clear(Body);
        var s = Ui.State;
        if (s.Data is not { } d)
        {
            Body.AddChild(MenuKit.Heading("Your House"));
            Body.AddChild(HousingUi.Line(s.HasNoHouse ? "You don't own a house." : "Asking the server about your house…", MenuKit.Ink));
            if (s.HasNoHouse)
                Body.AddChild(HousingUi.Line("To buy one, find one on the For Sale tab, go there, and use the covenant crystal (the sign) outside. Its price and requirements show in a window, with a Buy button.", MenuKit.Muted));
            Body.AddChild(Buttons(("Refresh", "Ask the server again", Ui.Ask, true)));
            return;
        }

        Body.AddChild(MenuKit.Heading("Your " + HouseText.TypeName(d.Type)));
        if (d.BuyTime != 0) Body.AddChild(HousingUi.Line($"Bought on {HouseText.Date(d.BuyTime)}.", MenuKit.Ink));
        if (!d.MaintenanceFree && d.RentTime != 0) Body.AddChild(HousingUi.Line($"This upkeep period ends {HouseText.Date(d.RentTime)}.", MenuKit.Ink));
        Body.AddChild(HousingUi.Line(HouseText.Upkeep(d), d.UpkeepPaid ? MenuKit.Value : MenuKit.Warning, bold: true));
        if (!d.MaintenanceFree)
        {
            Body.AddChild(HousingUi.Line("Upkeep each period:", MenuKit.Gold));
            HousingUi.Costs(Body, Ui.Plan(d.Rent), showCarried: false);
            if (!d.UpkeepPaid) Body.AddChild(HousingUi.Line("Pay it by using your house's covenant crystal.", MenuKit.Muted, size: 14));
        }

        Body.AddChild(MenuKit.Heading("Who May Come In"));
        var a = s.Access;
        Body.AddChild(MenuKit.Check("Open to everyone", a?.Open ?? false, on => Ui.Do(q => HouseMessages.SetOpen(q, on))));
        Body.AddChild(MenuKit.Check("My allegiance may come in", a?.AllegianceGuests ?? false, on => Ui.Do(q => HouseMessages.SetAllegianceGuests(q, on))));
        Body.AddChild(MenuKit.Check("My allegiance may use my storage", a?.AllegianceStorage ?? false, on => Ui.Do(q => HouseMessages.SetAllegianceStorage(q, on))));

        Body.AddChild(HousingUi.Line(a is null ? "Guests: (asking…)" : $"Guests ({a.Guests.Count}):", MenuKit.Gold));
        if (a is not null)
        {
            foreach (var g in a.Guests)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 8);
                row.AddChild(HousingUi.Line(g.Name, MenuKit.Ink));
                var storage = MenuKit.Check("Storage", g.Storage, on => Ui.Do(q => HouseMessages.SetStorage(q, g.Name, on)));
                storage.TooltipText = $"Let {g.Name} open your chests";
                row.AddChild(storage);
                var remove = MenuKit.Button("Remove", () => Ui.Do(q => HouseMessages.RemoveGuest(q, g.Name)), min: 80, low: true);
                remove.TooltipText = $"Take {g.Name} off the guest list";
                row.AddChild(remove);
                Body.AddChild(row);
            }
            if (a.Guests.Count == 0) Body.AddChild(HousingUi.Line("No guests yet.", MenuKit.Muted));
        }
        var add = new HBoxContainer();
        add.AddThemeConstantOverride("separation", 8);
        _guestName = MenuKit.Field("Player name", 0, 32);
        _guestName.Text = typed;
        _guestName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        void AddGuest()
        {
            string name = _guestName!.Text.Trim();
            if (name == "") return;
            _guestName.Text = "";
            Ui.Do(q => HouseMessages.AddGuest(q, name));
        }
        _guestName.TextSubmitted += _ => AddGuest();
        add.AddChild(_guestName);
        add.AddChild(MenuKit.Button("Add guest", AddGuest));
        Body.AddChild(add);
        bool any = a?.Guests.Count > 0;
        Body.AddChild(Buttons(
            ("All storage", "Let every guest open your chests", () => Ui.Do(HouseMessages.AddAllStorage), any),
            ("No storage", "Let no guest open your chests", () => Ui.Do(HouseMessages.RemoveAllStorage), any),
            ("Remove all", "Empty the guest list", () => Confirm("Remove every guest?", () => Ui.Do(HouseMessages.RemoveAllGuests)), any)));
        Body.AddChild(Buttons(
            ("Boot everyone", "Send everyone who isn't allowed in out of your house", () => Ui.Do(HouseMessages.BootEveryone), true),
            ("Show hooks", "Show the empty wall and floor hooks", () => Ui.Do(q => HouseMessages.SetHooksVisible(q, true)), true),
            ("Hide hooks", "Hide the empty hooks", () => Ui.Do(q => HouseMessages.SetHooksVisible(q, false)), true)));

        Body.AddChild(MenuKit.Heading("Travel and Ownership"));
        Body.AddChild(Buttons(
            ("House recall", "Recall to your house", () => Ui.Do(HouseMessages.Recall), true),
            ("Mansion recall", "Recall to your monarch's mansion or villa", () => Ui.Do(HouseMessages.MansionRecall), true),
            ("Refresh", "Ask the server again", Ui.Ask, true)));
        Body.AddChild(Buttons(("Abandon…", "Give up your house (it can't be undone)", () => Confirm(
            "Abandon your house? You lose it and what you paid for it. This can't be undone.", () => Ui.Do(HouseMessages.Abandon)), true)));
    }

    private void Confirm(string text, Action yes) =>
        QuestionWindow.Ask(GetParent(), "My House", text, ("Yes", yes), ("No", null));

    public new bool Visible
    {
        get => base.Visible;
        set { base.Visible = value; if (value) Refresh(); }
    }
}

/// <summary>A house's sign (covenant crystal): who owns it, what it costs, who may buy it; Buy, or Pay upkeep at your own.</summary>
public partial class HouseSignWindow : HousingWindow
{
    public HouseSignWindow(HousingUi ui) : base(ui, "House", new Vector2(460, 330)) => Name = "HouseSign";

    /// <summary>A sign was used: show it.</summary>
    public void ShowSign()
    {
        base.Visible = true;
        MoveToFront();
        Refresh();
    }

    public override void Refresh()
    {
        if (!Visible || Ui.State.Profile is not { } p) return;
        HousingUi.Clear(Body);
        uint me = Ui.MyGuid;
        bool mine = p.OwnerId != 0 && p.OwnerId == me;
        Title.Text = HouseText.Heading(p, me);

        if (p.ForSale)
        {
            Body.AddChild(MenuKit.Heading("Price"));
            var plan = Ui.Plan(p.Buy);
            HousingUi.Costs(Body, plan, showCarried: true);
            Body.AddChild(MenuKit.Heading("Who May Buy It"));
            Body.AddChild(HousingUi.Line(HouseText.Requirements(p), MenuKit.Ink));
            Body.AddChild(HousingUi.Line("You may own one house at a time. The price is taken from your packs; trade notes count towards pyreals, and only what is owed is taken from each stack.", MenuKit.Muted, size: 14));
            var items = HousePay.Items(plan);
            bool covered = plan.All(l => l.Covered);
            Body.AddChild(Buttons(
                ("Buy", covered ? "Buy the house, paying with the items above" : "You don't carry everything it costs",
                    () => QuestionWindow.Ask(GetParent(), "Buy House", $"Buy this {HouseText.TypeName(p.Type).ToLowerInvariant()}? The price is taken from your packs.",
                        ("Buy", () => Ui.Do(q => HouseMessages.Buy(q, p.Slumlord, items))), ("Cancel", null)),
                    covered && items.Count > 0),
                ("Close", "", () => base.Visible = false, true)));
        }
        else
        {
            if (!mine && p.OwnerId != 0) Body.AddChild(HousingUi.Line($"This house belongs to {(p.OwnerName == "" ? "someone else" : p.OwnerName)}.", MenuKit.Ink));
            else if (!mine) Body.AddChild(HousingUi.Line("This house isn't for sale.", MenuKit.Ink));
            Body.AddChild(MenuKit.Heading(p.MaintenanceFree ? "Upkeep (none needed)" : "Upkeep"));
            var plan = Ui.Plan(p.Rent);
            HousingUi.Costs(Body, plan, showCarried: mine);
            var items = plan.SelectMany(l => l.Items).Distinct().ToList();
            var rows = new List<(string, string, Action, bool)>();
            if (mine && !p.MaintenanceFree)
                rows.Add(("Pay upkeep", items.Count > 0 ? "Pay what you carry towards the upkeep" : "You carry nothing the upkeep needs",
                    () => Ui.Do(q => HouseMessages.Rent(q, p.Slumlord, items)), items.Count > 0));
            if (mine) rows.Add(("My House…", "Open My House", () => { if (!Ui.House.Visible) Ui.Toggle(); }, true));
            rows.Add(("Close", "", () => base.Visible = false, true));
            Body.AddChild(Buttons(rows.ToArray()));
        }
    }
}
