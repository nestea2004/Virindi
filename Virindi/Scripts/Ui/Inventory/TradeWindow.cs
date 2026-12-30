using System;
using AcClient.Core.World;
using AcClient.Core.World.Trade;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The secure trade window, in the vendor window's look: your offer at the left, your partner's
/// at the right, each with whether that side has accepted. Drop items from your packs anywhere
/// on it (or right-click them while it is open) to put them in. Accept agrees to the trade as it
/// stands (pressed again it takes that back); any change to either offer clears both acceptances,
/// as the server does. Clear empties both offers; Close ends the trade. Opens by itself when a
/// trade starts, either way round.
/// </summary>
public partial class TradeWindow : FramelessWindow
{
    // Places from the window's top left: two boxes of 6 by 3 slots (one every 42) under the head.
    private const int Width = 580, Height = 312, Head = 36, Columns = 6, Rows = 3;
    private const int LeftBox = 18, RightBox = 306, BoxTop = 74, BoxWidth = 256, BoxHeight = 130;

    private readonly InventoryContext _context;
    private readonly Label _title, _mineHead, _theirsHead, _mineState, _theirsState, _hint;
    private readonly ItemGrid _mine, _theirs;
    private readonly Button _accept, _clear;

    /// <summary>The trade as the server tells it; fed by <see cref="InventoryUi.ForClient"/>.</summary>
    public TradeSession Session { get; } = new();

    /// <summary>Any object the client knows of (the partner, and their items in the trade).</summary>
    public Func<uint, WorldObject?>? Find { get; set; }
    public Action<uint>? AddItem { get; set; }
    public Action<uint>? Accept { get; set; }
    public Action? Decline { get; set; }
    public Action? Reset { get; set; }
    public Action? CloseTrade { get; set; }

    public TradeWindow(InventoryContext context)
    {
        _context = context;
        Name = "Trade";
        Visible = false;
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));

        _title = Text("Trade", PackArt.Bold, 16, PackArt.Name, new Rect2(18, 11, Width - 70, 21));
        _mineHead = Text("Your offer", PackArt.Bold, 15, PackArt.Ink, new Rect2(LeftBox, 48, BoxWidth, 18));
        _theirsHead = Text("Their offer", PackArt.Bold, 15, PackArt.Ink, new Rect2(RightBox, 48, BoxWidth, 18));
        _mineState = Text("", PackArt.Regular, 14, PackArt.Dim, new Rect2(LeftBox, 48, BoxWidth, 18), HorizontalAlignment.Right);
        _theirsState = Text("", PackArt.Regular, 14, PackArt.Dim, new Rect2(RightBox, 48, BoxWidth, 18), HorizontalAlignment.Right);

        _mine = Grid(LeftBox, mine: true);
        _theirs = Grid(RightBox, mine: false);

        _accept = PackArt.RedButton("Accept", new Vector2(120, 32));
        _accept.Position = new Vector2(LeftBox, 218);
        _accept.Pressed += AcceptPressed;
        AddChild(_accept);
        _clear = PackArt.RedButton("Clear", new Vector2(120, 32));
        _clear.Position = new Vector2(LeftBox + 130, 218);
        _clear.TooltipText = "Take everything out of both offers";
        _clear.Pressed += () => Reset?.Invoke();
        AddChild(_clear);
        var close = PackArt.RedButton("Close", new Vector2(120, 32));
        close.Position = new Vector2(RightBox + BoxWidth - 120, 218);
        close.TooltipText = "End the trade (nothing changes hands)";
        close.Pressed += OnClosePressed;
        AddChild(close);
        _hint = Text("", PackArt.Regular, 14, PackArt.Dim, new Rect2(LeftBox, 262, Width - 36, 36));
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.ClipText = false;

        Session.Changed += Refresh;
        Session.Opened += _ => { Visible = true; MoveToFront(); Refresh(); };
        Session.Closed += () => Visible = false;
    }

    public override void _EnterTree() => _context.Model.Changed += OnInventoryChanged;
    public override void _ExitTree() => _context.Model.Changed -= OnInventoryChanged;

    // Inventory changes can arrive on the network thread. Check the window on the main thread.
    private void OnInventoryChanged() => Callable.From(RefreshIfVisible).CallDeferred();

    private void RefreshIfVisible()
    {
        if (IsInstanceValid(this) && IsInsideTree() && Visible) Refresh();
    }

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, Head);
        PackArt.DrawListBox(this, new Rect2(LeftBox, BoxTop, BoxWidth, BoxHeight));
        PackArt.DrawListBox(this, new Rect2(RightBox, BoxTop, BoxWidth, BoxHeight));
        // The two sides' acceptance: a green line under each box once that side has accepted.
        if (Session.IAccepted) DrawRect(new Rect2(LeftBox, BoxTop + BoxHeight + 2, BoxWidth, 3), Accepted);
        if (Session.TheyAccepted) DrawRect(new Rect2(RightBox, BoxTop + BoxHeight + 2, BoxWidth, 3), Accepted);
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    /// <summary>Closing the window ends the trade.</summary>
    protected override void OnClosePressed()
    {
        if (Session.IsOpen) CloseTrade?.Invoke();
        base.OnClosePressed();
    }

    /// <summary>An item of yours can go in: carried (not worn), not a pack, not already in.</summary>
    public bool CanOffer(uint guid) =>
        Session.IsOpen && guid != _context.Model.PlayerGuid && _context.Model.IsCarried(guid)
        && _context.Model.Get(guid) is { } item && !item.Type.HasFlag(ItemType.Container) && !Session.IsOffered(guid);

    /// <summary>Puts an item in (a drop, or a right-click in your packs while the window is open); false when it can't go.</summary>
    public bool Offer(uint guid)
    {
        if (!Visible || !CanOffer(guid)) return false;
        AddItem?.Invoke(guid);
        return true;
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data) =>
        InventoryContext.ReadDrag(data) is { } drag && CanOffer(drag.Guid);

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (InventoryContext.ReadDrag(data) is { } drag) Offer(drag.Guid);
    }

    private void AcceptPressed()
    {
        if (Session.Partner is not { } partner) return;
        if (Session.IAccepted) Decline?.Invoke();
        else Accept?.Invoke(partner);
    }

    private void Refresh()
    {
        string partner = Session.Partner is { } p && Find?.Invoke(p) is { } who && who.Name.Length > 0 ? who.Name : "someone";
        _title.Text = $"Trade with {partner}";
        _theirsHead.Text = $"{partner}'s offer";
        _mine.Fill(Columns * Rows, i => i < Session.Mine.Count ? Object(Session.Mine[i]) : null);
        _theirs.Fill(Math.Max(Columns * Rows, Session.Theirs.Count), i => i < Session.Theirs.Count ? Find?.Invoke(Session.Theirs[i]) : null);
        SetState(_mineState, Session.IAccepted);
        SetState(_theirsState, Session.TheyAccepted);
        _accept.Text = Session.IAccepted ? "Un-accept" : "Accept";
        _accept.TooltipText = Session.IAccepted ? "Take back your acceptance" : "Agree to the trade as it stands; it goes through once you both have";
        _clear.Disabled = Session.Mine.Count == 0 && Session.Theirs.Count == 0;
        _hint.Text = Session.IAccepted && !Session.TheyAccepted ? $"Waiting for {partner} to accept."
            : Session.TheyAccepted && !Session.IAccepted ? $"{partner} has accepted. Accept to finish the trade."
            : Session.Mine.Count == 0 ? "Drop items from your packs here, or right-click them, to offer them. Any change clears both acceptances."
            : "Any change to either offer clears both acceptances.";
        QueueRedraw();
    }

    private WorldObject? Object(uint guid) => _context.Model.Get(guid) ?? Find?.Invoke(guid);

    private static void SetState(Label label, bool accepted)
    {
        label.Text = accepted ? "Accepted" : "Not accepted";
        label.AddThemeColorOverride("font_color", accepted ? Accepted : PackArt.Dim);
    }

    private static readonly Color Accepted = new(0.47f, 0.82f, 0.47f);

    private Label Text(string text, Font font, int size, Color colour, Rect2 at, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = PackArt.Text(text, font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        label.HorizontalAlignment = align;
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(label);
        return label;
    }

    private ItemGrid Grid(int left, bool mine)
    {
        var grid = new ItemGrid(_context, Columns, Rows) { MakeSlot = () => new TradeSlot(this), Position = new Vector2(left + 4, BoxTop + 4) };
        grid.Size = new Vector2(BoxWidth - 8, BoxHeight - 8);
        AddChild(grid);
        return grid;
    }

    /// <summary>A slot in the trade: shows and explains its item, but isn't dragged or used from here.</summary>
    private sealed partial class TradeSlot(TradeWindow window) : ItemSlot(window._context, default, PackArt.Slot)
    {
        protected override bool MarksOffered => false; // everything here is in the trade
        public override Variant _GetDragData(Vector2 atPosition) => default;
        public override bool _CanDropData(Vector2 atPosition, Variant data) => window._CanDropData(atPosition, data);
        public override void _DropData(Vector2 atPosition, Variant data) => window._DropData(atPosition, data);

        public override void _GuiInput(InputEvent e)
        {
            // No double-click use or wield from the trade window; hover and right-click (inspect) work as anywhere.
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left }) { AcceptEvent(); return; }
            base._GuiInput(e);
        }
    }
}
