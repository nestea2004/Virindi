using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>
/// AC's shortcut bar as a WoW-style quick bar: two rows of nine item slots under the bag bar.
/// Drag an item from your packs (or paperdoll) onto a slot to make a shortcut; click a slot, or
/// press its key, to use the item (wield it, eat it, open it...), the way a double-click does in
/// the backpack. Drag a shortcut to another slot to move it, or off the bar to clear it. The
/// server keeps the bar on the character, so it is there next login. Main thread only.
/// </summary>
public partial class QuickBar : PanelContainer
{
    public const int Columns = 9, Rows = 2, SlotSize = 30, Gap = 2;

    /// <summary>The bar's height in the HUD, for laying out what sits above it: the panel's margins, the title and its gap, the slots.</summary>
    public const int Height = 2 * Margin + BarTitle.Height + TitleGap + Rows * SlotSize + (Rows - 1) * Gap;

    private const int Margin = 6, TitleGap = 2;

    private readonly InventoryContext _context;
    private readonly Shortcuts _shortcuts;
    private readonly Action<int, uint> _set;
    private readonly Action<int> _clear;
    private readonly QuickSlot[] _slots = new QuickSlot[Shortcuts.Count];
    private int _version = -1;
    private int _modelVersion;

    /// <param name="set">Puts an object in a slot (sent to the server).</param>
    /// <param name="clear">Empties a slot (sent to the server).</param>
    public QuickBar(InventoryContext context, Shortcuts shortcuts, Action<int, uint> set, Action<int> clear)
    {
        _context = context;
        _shortcuts = shortcuts;
        _set = set;
        _clear = clear;
        // ACUI's Shortcut Menu look: the thin-border panel on the stone ground.
        AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: Margin));

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", TitleGap);
        AddChild(column);
        // A drawn title of a fixed height, so the bar's height is exactly Height whatever the font.
        column.AddChild(new BarTitle("Quick bar", HudArt.Gold));
        var grid = new GridContainer { Columns = Columns };
        grid.AddThemeConstantOverride("h_separation", Gap);
        grid.AddThemeConstantOverride("v_separation", Gap);
        column.AddChild(grid);
        for (int i = 0; i < Shortcuts.Count; i++)
        {
            _slots[i] = new QuickSlot(this, i);
            grid.AddChild(_slots[i]);
        }
    }

    public override void _EnterTree()
    {
        _context.Model.Changed += OnInventoryChanged;
        _context.StackJoined += Follow;
        OnInventoryChanged();
    }

    public override void _ExitTree()
    {
        _context.Model.Changed -= OnInventoryChanged;
        _context.StackJoined -= Follow;
    }

    private void OnInventoryChanged() => System.Threading.Interlocked.Increment(ref _modelVersion);

    /// <summary>A stack on the bar went into another: its slot shows that one now, or empties if that one has a slot already.</summary>
    private void Follow(uint gone, uint into)
    {
        int slot = _shortcuts.IndexOf(gone);
        if (slot < 0) return;
        if (_shortcuts.IndexOf(into) >= 0) _clear(slot);
        else _set(slot, into);
    }

    public override void _Process(double delta)
    {
        int version = _shortcuts.Version * 7919 + System.Threading.Volatile.Read(ref _modelVersion);
        if (version == _version) return;
        _version = version;
        Refresh();
    }

    /// <summary>Redraws every slot from the shortcuts and the inventory.</summary>
    public void Refresh()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            var entry = _shortcuts[i];
            bool self = entry is { ObjectId: not 0 } se && se.ObjectId == _context.Model.PlayerGuid;
            var item = entry is { ObjectId: not 0 } e && !self ? _context.Model.Get(e.ObjectId) : null;
            _slots[i].SetItem(item);
            _slots[i].IsSelf = self;
            _slots[i].Placeholder = self ? AcuiArt.MainPack() : null;
            _slots[i].TooltipText = self ? "You (main pack). Press after a kit or mana stone to use it on yourself; drop one here to use it now; click to open your pack." : "";
            _slots[i].Missing = entry is { ObjectId: not 0 } && item is null && !self;
        }
    }

    /// <summary>The main-pack (you) shortcut was used with nothing picked up: open the backpack.</summary>
    public Action? OpenMainPack { get; set; }

    /// <summary>True while the player is typing (chat, menus): keys are left alone.</summary>
    public Func<bool>? IsTyping { get; set; }

    /// <summary>True while the spell bar is showing: plain number keys cast spells then, not shortcuts.</summary>
    public Func<bool>? SpellBarVisible { get; set; }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } || IsTyping?.Invoke() == true) return;
        bool spells = SpellBarVisible?.Invoke() == true;
        for (int n = 1; n <= 9; n++)
        {
            if (!Keybinds.Matches(e, GameAction.QuickSlot(n)) && (spells || !Keybinds.Matches(e, GameAction.ActionBar(n)))) continue;
            Use(n - 1);
            GetViewport().SetInputAsHandled();
            return;
        }
    }

    /// <summary>Uses the item in slot <paramref name="index"/> (0-17), as a double-click in the backpack would.</summary>
    public void Use(int index)
    {
        if (index < 0 || index >= _slots.Length) return;
        if (_slots[index].IsSelf)
        {
            _slots[index].Flash();
            if (!_context.UseArmedOnSelf()) OpenMainPack?.Invoke();
            return;
        }
        if (_slots[index].Item is not { } item) return;
        _slots[index].Flash();
        // With a mana stone picked up, a shortcut to an item is its target (charge that wand).
        if (_context.Armed is { } armed && armed.Guid != item.Guid && !InventoryContext.NeedsTarget(item)) { _context.UseArmedOn(item.Guid); return; }
        _context.Activate(item, _slots[index]);
    }

    /// <summary>The key label for slot <paramref name="index"/>: 1-9 on the first row (Ctrl+1-9 always works).</summary>
    private static string KeyLabel(int index) => index < 9 ? (index + 1).ToString() : "";

    // ------------------------------------------------------------------ drag payloads

    private static Variant ShortcutDrag(int index, uint item) =>
        new Godot.Collections.Dictionary { ["virindi_shortcut"] = index, ["virindi_item_ref"] = item };

    private static int? ReadShortcutDrag(Variant data) =>
        data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary() is var d && d.ContainsKey("virindi_shortcut") ? d["virindi_shortcut"].AsInt32() : null;

    private bool Accepts(Variant data) =>
        ReadShortcutDrag(data) is not null
        || InventoryContext.ReadDrag(data) is { } drag
            && (drag.Guid == _context.Model.PlayerGuid || _context.Model.Get(drag.Guid) is { } item && _context.Model.IsCarried(item.Guid));

    private void Dropped(int index, Variant data)
    {
        if (ReadShortcutDrag(data) is int from)
        {
            if (from == index) return;
            var moving = _shortcuts[from];
            var there = _shortcuts[index];
            _clear(from);
            if (there is { ObjectId: not 0 } other) _set(from, other.ObjectId); // swap
            if (moving is { ObjectId: not 0 } m) _set(index, m.ObjectId);
        }
        else if (InventoryContext.ReadDrag(data) is { } onSelf && _slots[index].IsSelf
                 && _context.Model.Get(onSelf.Guid) is { } kit && InventoryContext.UsesOnSelf(kit))
        {
            // A kit or stone dropped on yourself: use it now.
            _context.Actions.UseOn(kit.Guid, _context.Model.PlayerGuid);
            return;
        }
        else if (InventoryContext.ReadDrag(data) is { } drag)
        {
            int existing = _shortcuts.IndexOf(drag.Guid);
            if (existing == index) return;
            if (existing >= 0) _clear(existing); // one shortcut per item
            _set(index, drag.Guid);
        }
        Refresh();
    }

    /// <summary>One quick bar square: an <see cref="ItemSlot"/> whose click uses the item and whose drops make shortcuts.</summary>
    private partial class QuickSlot : ItemSlot
    {
        private readonly QuickBar _bar;
        private readonly int _index;
        private double _flash;

        public QuickSlot(QuickBar bar, int index) : base(bar._context, default, SlotSize, "")
        {
            _bar = bar;
            _index = index;
            var key = new Label
            {
                Text = KeyLabel(index),
                Position = new Vector2(4, 1),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            key.AddThemeFontSizeOverride("font_size", 11);
            key.AddThemeColorOverride("font_color", HudArt.Ink with { A = 0.9f });
            key.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
            key.AddThemeConstantOverride("outline_size", 4);
            key.AddThemeConstantOverride("line_spacing", 0);
            AddChild(key);
        }

        /// <summary>The shortcut points at something no longer carried (sold, dropped): drawn dimmed.</summary>
        public bool Missing { get; set; }

        /// <summary>This slot holds the main pack: it stands in for the player.</summary>
        public bool IsSelf { get; set; }

        public void Flash() { _flash = 0.18; QueueRedraw(); }

        public override void _Process(double delta)
        {
            if (_flash <= 0) return;
            _flash -= delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            base._Draw();
            var inside = HudArt.SlotInside(new Rect2(Vector2.Zero, Size));
            if (_flash > 0) DrawRect(inside, new Color(1f, 0.9f, 0.5f, (float)(_flash / 0.18) * 0.35f));
            if (Missing) DrawRect(inside, new Color(0.5f, 0f, 0f, 0.35f));
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                _bar.Use(_index);
                AcceptEvent();
            }
            else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } && Item is not null)
            {
                _bar._context.Inspect(Item, window: true);
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            if (_bar._shortcuts[_index] is not { ObjectId: not 0 } entry) return default;
            var holder = new Control();
            if (Item is not null && _bar._context.Icons?.For(Item) is { } icon)
                holder.AddChild(new TextureRect { Texture = icon, Size = new Vector2(32, 32), Position = new Vector2(-16, -16), Modulate = new Color(1, 1, 1, 0.85f), TextureFilter = TextureFilterEnum.Nearest });
            else
                holder.AddChild(new ColorRect { Color = HudArt.Gold with { A = 0.5f }, Size = new Vector2(24, 24), Position = new Vector2(-12, -12) });
            SetDragPreview(holder);
            _dragging = true;
            return ShortcutDrag(_index, entry.ObjectId);
        }

        private bool _dragging;

        public override void _Notification(int what)
        {
            base._Notification(what);
            // Dragged off the bar and let go anywhere that didn't take it: the shortcut is removed.
            if (what == NotificationDragEnd && _dragging)
            {
                _dragging = false;
                if (!GetViewport().GuiIsDragSuccessful()) { _bar._clear(_index); _bar.Refresh(); }
            }
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            bool can = _bar.Accepts(data);
            ShowDropHover(can);
            return can;
        }

        public override void _DropData(Vector2 atPosition, Variant data) => _bar.Dropped(_index, data);
    }
}
