using AcClient.Core.World;
using Godot;
using Virindi.Ui.Inventory;

namespace Virindi.Ui.Hud;

/// <summary>
/// The bag bar: the side packs and the main backpack, with the foci the player carries in their
/// own framed group above it (shown only when there are any). Click one to open it
/// in the backpack window; drop an item on one to put it inside. Each pack shows how many slots
/// it has free (the main pack: free slots in all packs together), and a burden meter runs under
/// the bags. Packs appear once an <see cref="InventoryUi"/> feeds <see cref="SetPacks"/> and
/// <see cref="SetBurden"/>; until then the slots are empty.
/// </summary>
public partial class BagBar : PanelContainer
{
    /// <summary>The usual number of side-pack slots (packs and foci together); <see cref="SlotCount"/> gives the real one.</summary>
    public const int SidePackCount = 7;

    /// <summary>Side pack and focus buttons, and the main pack's.</summary>
    public const int PackSize = 30, MainSize = 40;

    private const int Margin = 6, TitleGap = 2, ButtonGap = 3, GroupGap = 6, BurdenHeight = 14;

    /// <summary>The bags group's height (title, the main pack's row, the burden meter): the bar's height without foci.</summary>
    public const int Height = 2 * Margin + BarTitle.Height + TitleGap + MainSize + TitleGap + BurdenHeight;

    /// <summary>The foci group's height, added above the bags (with a <see cref="GroupGap"/>) while the player carries foci.</summary>
    public const int FociHeight = 2 * Margin + BarTitle.Height + TitleGap + PackSize;

    /// <summary>The bar's height as shown now: <see cref="Height"/>, plus the foci group when it is visible.</summary>
    public int CurrentHeight => Height + (_fociGroup.Visible ? GroupGap + FociHeight : 0);

    private readonly List<PackButton> _packs = new();
    private readonly List<PackButton> _foci = new();
    private readonly PackButton _main;
    private readonly HBoxContainer _bagRow, _fociRow;
    private readonly Control _fociGroup;
    private readonly BurdenMeter _burden = new();

    public BagBar()
    {
        // No frame of its own: the foci group (only with foci) above the bags group.
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var groups = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        groups.AddThemeConstantOverride("separation", GroupGap);
        AddChild(groups);

        _fociRow = Group(groups, "Foci", new Color(0.72f, 0.62f, 0.95f), out _fociGroup);
        _fociGroup.Visible = false;

        _bagRow = Group(groups, "Bags", HudArt.Gold, out _);
        _main = new PackButton(this, MainSize, "Pack");
        _bagRow.AddChild(_main);
        _bagRow.GetParent().AddChild(_burden);
        EnsureButtons(SidePackCount, 0);
    }

    /// <summary>The number of side-pack slots the character has (7, or 8 with the augmentation); null: <see cref="SidePackCount"/>. Read by <see cref="SetPacks"/>.</summary>
    public Func<int>? SlotCount { get; set; }

    /// <summary>Makes at least <paramref name="bags"/> bag buttons (before the main pack) and <paramref name="foci"/> focus buttons.</summary>
    private void EnsureButtons(int bags, int foci)
    {
        while (_packs.Count < bags)
        {
            var button = new PackButton(this, PackSize, "") { SizeFlagsVertical = SizeFlags.ShrinkEnd };
            _bagRow.AddChild(button);
            _bagRow.MoveChild(button, _packs.Count); // before the main pack
            _packs.Add(button);
        }
        while (_foci.Count < foci)
        {
            var button = new PackButton(this, PackSize, "", clickable: false) { SizeFlagsVertical = SizeFlags.ShrinkEnd };
            _fociRow.AddChild(button);
            _foci.Add(button);
        }
    }

    /// <summary>A framed, titled group in the bar (the ACUI thin-border panel); returns its row of buttons.</summary>
    private static HBoxContainer Group(Container parent, string title, Color accent, out Control box)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
        panel.AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: Margin));
        parent.AddChild(panel);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", TitleGap);
        panel.AddChild(column);
        column.AddChild(new BarTitle(title, accent));
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("separation", ButtonGap);
        column.AddChild(row);
        box = panel;
        return row;
    }

    /// <summary>A pack was clicked: its guid, or the player's guid for the main backpack.</summary>
    public event Action<uint>? PackClicked;

    /// <summary>An item was dropped on a pack: item guid, container guid.</summary>
    public event Action<uint, uint>? ItemDropped;

    /// <summary>A pack or focus was dragged to side-pack slot N (its guid, the slot): reorder them.</summary>
    public event Action<uint, int>? PackMoved;

    /// <summary>True for packs and foci (what may be moved between side-pack slots); set by the inventory UI.</summary>
    public Func<uint, bool>? IsSideItem { get; set; }

    /// <summary>The icon for the main backpack: the inventory UI passes a pack icon from the dats.</summary>
    public Texture2D? MainPackIcon { get; set; }

    /// <summary>Where pack icons come from; null draws the packs' initials.</summary>
    public ItemIcons? Icons { get; set; }

    /// <summary>
    /// Shows the carried side packs (in slot order) and which guid the main backpack is. Packs and
    /// foci share the <see cref="SlotCount"/> side slots: the bags row shows each pack, then the
    /// slots left free as empty bag slots; the foci row shows only the foci carried (hidden without any).
    /// <paramref name="freeSlots"/> gives a pack's free slots (null: no counts); the main pack shows
    /// <paramref name="totalFree"/>, the free slots of every pack, with <paramref name="mainFree"/> in its tooltip.
    /// </summary>
    public void SetPacks(IReadOnlyList<WorldObject> packs, uint player, Func<uint, int>? freeSlots = null, int totalFree = -1, int mainFree = -1)
    {
        // Side slots hold both packs and foci; show them apart.
        var bags = packs.Where(p => p.Type.HasFlag(ItemType.Container)).ToList();
        var foci = packs.Where(p => !p.Type.HasFlag(ItemType.Container)).ToList();
        int slots = Math.Max(SlotCount?.Invoke() ?? SidePackCount, packs.Count);
        int bagSlots = Math.Max(0, slots - foci.Count); // the packs, then the free slots
        EnsureButtons(bagSlots, foci.Count);
        // Each button remembers which side-pack slot (packs and foci counted together) it shows,
        // so dragging one onto another moves it there; empty bag slots take it at the end.
        int Side(WorldObject? o) => o is null ? packs.Count : IndexOf(packs, o.Guid);
        for (int i = 0; i < _packs.Count; i++)
        {
            var pack = i < bags.Count ? bags[i] : null;
            int free = pack is not null && freeSlots is not null ? freeSlots(pack.Guid) : -1;
            string tip = pack is null ? "Empty side-pack slot" : ItemSlot.Describe(pack) + (free >= 0 ? $"\n{free} slot{(free == 1 ? "" : "s")} free" : "") + "\nDrag to move it to another slot";
            _packs[i].Visible = i < bagSlots;
            _packs[i].Set(pack?.Guid ?? 0, pack is null ? null : Icons?.For(pack), i < bagSlots ? tip : "", pack?.Name ?? "", free);
            _packs[i].SideIndex = Side(pack);
        }
        for (int i = 0; i < _foci.Count; i++)
        {
            var focus = i < foci.Count ? foci[i] : null;
            _foci[i].Visible = focus is not null;
            _foci[i].Set(focus?.Guid ?? 0, focus is null ? null : Icons?.For(focus), focus is null ? "" : ItemSlot.Describe(focus) + "\nDrag to move it to another slot", focus?.Name ?? "");
            _foci[i].SideIndex = Side(focus);
        }
        _fociGroup.Visible = foci.Count > 0;
        string counts = $"{bags.Count} pack{(bags.Count == 1 ? "" : "s")}, {foci.Count} foc{(foci.Count == 1 ? "us" : "i")} in {slots} side slots";
        string mainTip = (totalFree < 0 ? "Backpack"
            : $"Backpack\n{totalFree} slot{(totalFree == 1 ? "" : "s")} free in all packs" + (mainFree >= 0 ? $" ({mainFree} in the main pack)" : "")) + "\n" + counts;
        _main.Set(player, MainPackIcon, mainTip, "Pack", totalFree);
        _main.SideIndex = -1;
    }

    private static int IndexOf(IReadOnlyList<WorldObject> list, uint guid)
    {
        for (int i = 0; i < list.Count; i++) if (list[i].Guid == guid) return i;
        return list.Count;
    }

    /// <summary>The burden meter: what is carried and the character's capacity at 100% (0: unknown).</summary>
    public void SetBurden(int burden, int capacity) => _burden.Set(burden, capacity);

    /// <summary>
    /// A thin bar under the bags: burden as a share of capacity. Gold up to 100%, orange while
    /// slowed (to 200%), red when too heavy to move; the bar's full width is 300%, the most you
    /// can carry, with ticks at 100% and 200%.
    /// </summary>
    private partial class BurdenMeter : Control
    {
        private int _burden, _capacity;

        public BurdenMeter()
        {
            CustomMinimumSize = new Vector2(0, BurdenHeight);
            MouseFilter = MouseFilterEnum.Stop;
        }

        public void Set(int burden, int capacity)
        {
            if (burden == _burden && capacity == _capacity) return;
            _burden = burden;
            _capacity = capacity;
            double f = AcClient.Core.World.Inventory.Burden.Fraction(burden, capacity);
            TooltipText = capacity <= 0
                ? $"Burden {burden:N0}"
                : $"Burden {burden:N0} / {capacity:N0} ({f * 100:0}%)\nOver 100% you slow down; at 200% you can't move;\nyou can't pick anything up past 300%.";
            QueueRedraw();
        }

        public override void _Draw()
        {
            // The target window's slim meter (11 high, drawn at its own size), its fill recoloured
            // gold, orange or red by how loaded you are.
            var rect = new Rect2(0, 3, Size.X, 11);
            double f = AcClient.Core.World.Inventory.Burden.Fraction(_burden, _capacity);
            var colour = f >= AcClient.Core.World.Inventory.Burden.Immobile ? new Color(0.92f, 0.20f, 0.16f)
                : f > AcClient.Core.World.Inventory.Burden.Slowed ? new Color(0.95f, 0.55f, 0.14f) : new Color(0.86f, 0.70f, 0.30f);
            var spec = HudArt.ToolbarHealth.WithTint(colour);
            float share = _capacity > 0 ? (float)Math.Min(1, f / AcClient.Core.World.Inventory.Burden.Limit) : 0;
            HudArt.DrawMeter(this, rect, spec, share);
            var inner = HudArt.MeterInside(rect, spec);
            if (_capacity > 0)
            {
                for (int tick = 1; tick <= 2; tick++)
                {
                    float x = inner.Position.X + inner.Size.X * tick / 3f;
                    DrawLine(new Vector2(x, inner.Position.Y), new Vector2(x, inner.End.Y), new Color(0, 0, 0, 0.7f), 1);
                }
            }
            string text = _capacity > 0 ? $"Burden {f * 100:0}%" : $"Burden {_burden:N0}";
            var font = ThemeDB.FallbackFont;
            var measure = font.GetStringSize(text, HorizontalAlignment.Left, -1, 10);
            var at = new Vector2((Size.X - measure.X) / 2, rect.Position.Y + (rect.Size.Y + measure.Y) / 2 - 2);
            DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, 10, 3, Colors.Black);
            DrawString(font, at, text, HorizontalAlignment.Left, -1, 10, HudArt.Ink);
        }
    }

    /// <summary>One pack in the bar: an ACUI slot (empty or filled; ready, hover, held; drop while a dragged item would go in) with the pack's icon.</summary>
    private partial class PackButton : Control
    {
        private readonly BagBar _bar;
        private readonly string _caption;
        private uint _container;
        private Texture2D? _icon;
        private string _name = "";
        private int _free = -1;
        private bool _hover, _dropHover;

        private readonly bool _clickable;

        /// <summary>The side-pack slot this button shows (-1: the main pack).</summary>
        public int SideIndex { get; set; } = -1;

        public PackButton(BagBar bar, int size, string caption, bool clickable = true)
        {
            _clickable = clickable;
            _bar = bar;
            _caption = caption;
            CustomMinimumSize = new Vector2(size, size);
            MouseFilter = MouseFilterEnum.Stop;
            TextureFilter = TextureFilterEnum.Nearest;
            MouseEntered += () => { _hover = true; QueueRedraw(); };
            MouseExited += () => { _hover = false; _dropHover = false; QueueRedraw(); };
            GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left }) QueueRedraw(); };
        }

        public void Set(uint container, Texture2D? icon, string tooltip, string name, int free = -1)
        {
            _free = container == 0 ? -1 : free;
            _container = container;
            _icon = icon;
            _name = name;
            TooltipText = tooltip;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var box = new Rect2(Vector2.Zero, Size);
            bool live = _container != 0;
            bool held = live && _hover && Input.IsMouseButtonPressed(MouseButton.Left);
            HudArt.DrawSlot(this, box, live ? HudArt.SlotKind.Filled : HudArt.SlotKind.Empty, HudArt.LookOf(_dropHover, false, _hover && live, held));
            if (_icon is not null) HudArt.DrawIcon(this, _icon, box);
            else
            {
                string text = _caption != "" ? _caption : _name.Length > 0 ? _name[..1] : "";
                var font = ThemeDB.FallbackFont;
                int fontSize = _caption != "" ? 11 : 14;
                var measure = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
                DrawString(font, new Vector2((Size.X - measure.X) / 2, (Size.Y + measure.Y) / 2 - 3), text,
                    HorizontalAlignment.Left, -1, fontSize, _caption != "" ? HudArt.InkMuted : HudArt.Gold);
            }
            if (_free >= 0)
            {
                // Free slots in the corner, red when the pack is full (WoW-style bag counts).
                string count = _free.ToString();
                var font = ThemeDB.FallbackFont;
                var measure = font.GetStringSize(count, HorizontalAlignment.Left, -1, 12);
                var at = new Vector2(Size.X - measure.X - 2, Size.Y - 3);
                HudArt.DrawOutlined(this, font, at, count, 12, _free == 0 ? new Color(1f, 0.38f, 0.32f) : HudArt.Ink, 4);
            }
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && _container != 0 && _clickable)
            {
                _bar.PackClicked?.Invoke(_container);
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            if (_container == 0) return default; // the main pack drags as "you" (quick bar, vendor's sell box)
            var holder = new Control();
            if (_icon is not null)
                holder.AddChild(new TextureRect { Texture = _icon, Size = new Vector2(32, 32), Position = new Vector2(-16, -16), Modulate = new Color(1, 1, 1, 0.85f) });
            SetDragPreview(holder);
            return InventoryContext.DragData(_container, split: false);
        }

        private bool IsMove(uint guid) => SideIndex >= 0 && guid != _container && _bar.IsSideItem?.Invoke(guid) == true;

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            bool can = CanDrop(data);
            if (can != _dropHover) { _dropHover = can; QueueRedraw(); }
            return can;
        }

        private bool CanDrop(Variant data)
        {
            if (InventoryContext.ReadDrag(data) is not { } drag) return false;
            if (IsMove(drag.Guid)) return true;                              // a pack or focus: move it here
            return _clickable && _container != 0 && drag.Guid != _container; // anything else: put it inside
        }

        public override void _Notification(int what)
        {
            if (what == NotificationDragEnd && _dropHover) { _dropHover = false; QueueRedraw(); }
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (InventoryContext.ReadDrag(data) is not { } drag) return;
            if (IsMove(drag.Guid)) _bar.PackMoved?.Invoke(drag.Guid, SideIndex);
            else _bar.ItemDropped?.Invoke(drag.Guid, _container);
        }
    }
}
