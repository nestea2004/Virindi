using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The spell components panel (retail's Components tab), a drawer on the backpack's side: the tab
/// on its edge opens it, and it moves and closes with the backpack. Each component shows how many
/// you carry and how many to keep; type in the Keep box to change that (the server remembers it per
/// character). At a vendor, Refill puts what you are short of on the Buying list.
/// </summary>
public partial class ComponentsPanel : Control
{
    public const int Width = 330;
    private const int TabWidth = 26, TabHeight = 58, TabTop = 92, Pad = 10, Foot = 74, KeepWidth = 67, HaveWidth = 42;
    private static readonly Color Low = new(1f, 0.45f, 0.38f);

    private readonly InventoryContext _context;
    private readonly Control _backpack;
    private readonly Button _tab, _refill, _all;
    private readonly VBoxContainer _list;
    private readonly Label _note;
    private readonly List<(SpellComponentInfo Info, Label Name, Label Have, LineEdit Keep)> _rows = new();
    private string _shown = "";
    private IReadOnlyDictionary<uint, int>? _levelsSeen;
    private VendorInfo? _shopSeen;

    /// <summary>Every component there is, from the game files.</summary>
    public IReadOnlyList<SpellComponentInfo> Known { get; set; } = [];
    /// <summary>How many of each to keep, by item class.</summary>
    public Func<IReadOnlyDictionary<uint, int>>? Levels { get; set; }
    public Action<uint, int>? Keep { get; set; }
    /// <summary>The vendor being shopped at, or null.</summary>
    public Func<VendorInfo?>? Shop { get; set; }
    /// <summary>Puts these on the vendor's Buying list.</summary>
    public Action<IReadOnlyList<(WorldObject Item, int Amount)>>? Buy { get; set; }
    /// <summary>The drawer was opened.</summary>
    public event Action? Opened;

    public ComponentsPanel(InventoryContext context, Control backpack)
    {
        _context = context;
        _backpack = backpack;
        Name = "Components";
        MouseFilter = MouseFilterEnum.Pass; // a drag on its ground moves the backpack
        Size = new Vector2(Width, backpack.Size.Y);

        _tab = new Button { FocusMode = FocusModeEnum.None, Size = new Vector2(TabWidth, TabHeight), ExpandIcon = true, IconAlignment = HorizontalAlignment.Center };
        foreach (var (state, art) in new[] { ("normal", "button_grey"), ("hover", "button_grey_hover"), ("pressed", "button_grey_pressed"), ("hover_pressed", "button_grey_pressed") })
            _tab.AddThemeStyleboxOverride(state, AcuiArt.Nine(art, 3, 3, 3, 3));
        _tab.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _tab.Pressed += Toggle;
        backpack.AddChild(_tab);

        Add(PackArt.Text("Spell Components", PackArt.Bold, 16, PackArt.Name, shadow: 1), new Rect2(Pad, 12, 170, 21));
        _all = AcuiArt.LowButton(new Button { ToggleMode = true, FocusMode = FocusModeEnum.None });
        Add(_all, new Rect2(Width - Pad - 84, 10, 84, 24));
        _all.Toggled += _ => Refresh();
        var have = PackArt.Text("Have", PackArt.Regular, 13, PackArt.Dim);
        have.HorizontalAlignment = HorizontalAlignment.Right;
        Add(have, new Rect2(Width - Pad - 14 - KeepWidth - 6 - HaveWidth, 40, HaveWidth, 18));
        var keep = PackArt.Text("Keep", PackArt.Regular, 13, PackArt.Dim);
        keep.HorizontalAlignment = HorizontalAlignment.Center;
        Add(keep, new Rect2(Width - Pad - 14 - KeepWidth, 40, KeepWidth, 18));

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways };
        Add(scroll, new Rect2(Pad, 62, Width - 2 * Pad, Size.Y - 62 - Foot));
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 1);
        scroll.AddChild(_list);

        _note = PackArt.Text("", PackArt.Regular, 13, PackArt.Dim);
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _note.ClipText = true;
        Add(_note, new Rect2(Pad, Size.Y - Foot + 8, Width - 2 * Pad - 92, Foot - 16));
        _refill = PackArt.RedButton("Refill", new Vector2(84, 32));
        Add(_refill, new Rect2(Width - Pad - 84, Size.Y - Foot + 21, 84, 32));
        _refill.Pressed += () => Refill();
        Visible = GameSettings.Current.ComponentsOpen;
    }

    private void Add(Control child, Rect2 at)
    {
        AddChild(child);
        child.Position = at.Position;
        child.Size = at.Size;
    }

    public override void _Ready()
    {
        _backpack.ItemRectChanged += Place;
        // A prismatic taper on the tab: what the panel is about.
        const uint PrismaticTaper = 20631;
        if (Known.FirstOrDefault(k => k.Wcid == PrismaticTaper) is { } taper) _tab.Icon = IconOf(taper);
        Place();
        Refresh();
    }

    /// <summary>Lists every component, as Show all does (previews).</summary>
    public void ShowAll() => _all.ButtonPressed = true;

    public void Toggle()
    {
        Visible = !Visible;
        GameSettings.Current.ComponentsOpen = Visible;
        GameSettings.Current.Save();
        Place();
        Refresh();
        if (Visible) Opened?.Invoke();
    }

    /// <summary>At the backpack's left, or its right when there is no room; the tab sits on the outer edge.</summary>
    private void Place()
    {
        if (!IsInsideTree()) return;
        bool left = _backpack.Position.X >= Width + TabWidth;
        float out_ = Visible ? Width - 2 : 0;
        Position = new Vector2(left ? -Width + 2 : _backpack.Size.X - 2, 0);
        _tab.Position = new Vector2(left ? -out_ - TabWidth + 2 : _backpack.Size.X + out_ - 2, TabTop);
        _tab.TooltipText = Visible ? "Close the spell components" : "Spell components: what you carry, how many to keep, and refilling at a vendor";
    }

    public override void _Draw()
    {
        PackArt.DrawThinBorder(this, new Rect2(Vector2.Zero, Size));
        PackArt.DrawPackGround(this, new Rect2(2, 2, Size.X - 4, Size.Y - 4));
        PackArt.DrawRule(this, 2, 59, Size.X - 4);
        PackArt.DrawRule(this, 2, Size.Y - Foot, Size.X - 4);
    }

    public override void _Process(double delta)
    {
        // The amounts arrive with the character, and vendors come and go, without the packs changing.
        if (!IsVisibleInTree() || (ReferenceEquals(_levelsSeen, Levels?.Invoke()) && ReferenceEquals(_shopSeen, Shop?.Invoke()))) return;
        Refresh();
    }

    private IReadOnlyDictionary<uint, int> LevelsNow => Levels?.Invoke() ?? new Dictionary<uint, int>();
    private Dictionary<uint, int> Carried() => DesiredComponents.Count(_context.Model.AllCarried());

    /// <summary>Redraws from the packs and the kept amounts.</summary>
    public void Refresh()
    {
        if (!Visible) return;
        var levels = _levelsSeen = LevelsNow;
        var carried = Carried();
        _all.Text = _all.ButtonPressed ? "Mine only" : "Show all";
        _all.TooltipText = _all.ButtonPressed ? "Show only what you carry or keep" : "Show every component, to choose how many to keep";
        var rows = Known.Where(k => _all.ButtonPressed || carried.ContainsKey(k.Wcid) || levels.ContainsKey(k.Wcid))
            .OrderBy(k => Order(k.Kind)).ThenBy(k => k.Kind == ComponentKind.Scarab ? "" : k.Name, StringComparer.OrdinalIgnoreCase).ThenBy(k => k.Id).ToList();
        string shown = string.Join(",", rows.Select(r => r.Id));
        // Not while an amount is being typed: the row would go from under the cursor.
        if (shown != _shown && !_rows.Any(r => r.Keep.HasFocus())) { _shown = shown; Rebuild(rows); }
        foreach (var (info, name, have, keep) in _rows)
        {
            int n = carried.GetValueOrDefault(info.Wcid), want = levels.GetValueOrDefault(info.Wcid);
            have.Text = n.ToString("N0");
            have.AddThemeColorOverride("font_color", n < want ? Low : n == 0 ? PackArt.Dim : PackArt.Ink);
            name.AddThemeColorOverride("font_color", n == 0 && want == 0 ? PackArt.Dim : PackArt.Ink);
            if (!keep.HasFocus()) keep.Text = want > 0 ? want.ToString() : "";
        }
        ShowNote(levels, carried);
    }

    /// <summary>What casters look for first: scarabs, then tapers.</summary>
    private static int Order(ComponentKind kind) => kind switch { ComponentKind.Scarab => 0, ComponentKind.Taper => 1, ComponentKind.Pea => 9, _ => (int)kind };

    private void ShowNote(IReadOnlyDictionary<uint, int> levels, IReadOnlyDictionary<uint, int> carried)
    {
        var shop = _shopSeen = Shop?.Invoke();
        int missing = DesiredComponents.Short(levels, carried).Count;
        var buy = shop is null ? [] : DesiredComponents.Refill(shop, levels, carried);
        _refill.Disabled = buy.Count == 0;
        _refill.TooltipText = "Put what you are short of on the vendor's Buying list; nothing is paid until you press Buy All there";
        _note.Text = levels.Count == 0 ? "Type how many to keep of each; Refill then buys what's missing."
            : missing == 0 ? "You have all you want to keep."
            : shop is null ? $"{Kinds(missing)} low. Open a vendor to refill."
            : buy.Count == 0 ? $"{Kinds(missing)} low. This vendor sells none of them."
            : $"{Kinds(missing)} low; {buy.Count} sold here for {buy.Sum(b => shop.BuyCost(b.Item, b.Amount)):N0}{(shop.UsesAlternateCurrency ? "" : "p")}.";
    }

    private static string Kinds(int n) => n == 1 ? "1 kind is" : $"{n} kinds are";

    /// <summary>Puts what is short on the Buying list; says what happened (the @fillcomps command).</summary>
    public string Refill()
    {
        if (Shop?.Invoke() is not { } shop) return "Open a vendor first.";
        var levels = LevelsNow;
        if (levels.Count == 0) return "Set how many components to keep first: the tab at the side of your backpack.";
        var carried = Carried();
        int missing = DesiredComponents.Short(levels, carried).Count;
        if (missing == 0) return "You have all the components you want to keep.";
        var buy = DesiredComponents.Refill(shop, levels, carried);
        if (buy.Count == 0) return "This vendor sells none of the components you are short of.";
        Buy?.Invoke(buy);
        return $"{buy.Count} of the {missing} components you are short of are on the Buying list. Press Buy All to buy them.";
    }

    private void Rebuild(List<SpellComponentInfo> rows)
    {
        foreach (var child in _list.GetChildren()) { _list.RemoveChild(child); child.QueueFree(); }
        _rows.Clear();
        ComponentKind? kind = null;
        foreach (var info in rows)
        {
            if (info.Kind != kind)
            {
                kind = info.Kind;
                var head = PackArt.Text(kind switch { ComponentKind.Scarab => "Scarabs", ComponentKind.Taper => "Tapers", ComponentKind.Herb => "Herbs", ComponentKind.Powder => "Powders",
                    ComponentKind.Potion => "Potions", ComponentKind.Talisman => "Talismans", _ => "Peas" }, PackArt.Bold, 14, PackArt.Name, shadow: 1);
                head.CustomMinimumSize = new Vector2(0, 24);
                _list.AddChild(head);
            }
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass };
            line.AddThemeConstantOverride("separation", 6);
            line.AddChild(new TextureRect
            {
                Texture = IconOf(info), CustomMinimumSize = new Vector2(24, 24), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore,
            });
            var name = PackArt.Text(info.Name, PackArt.Regular, 14, PackArt.Ink);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.MouseFilter = MouseFilterEnum.Pass;
            name.TooltipText = info.Name;
            line.AddChild(name);
            var have = PackArt.Text("", PackArt.Regular, 14, PackArt.Ink);
            have.HorizontalAlignment = HorizontalAlignment.Right;
            have.CustomMinimumSize = new Vector2(HaveWidth, 0);
            line.AddChild(have);
            var keep = new LineEdit { MaxLength = 4, Alignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(KeepWidth, 24), PlaceholderText = "0", TooltipText = $"How many {info.Name} to keep", ContextMenuEnabled = false };
            keep.AddThemeFontSizeOverride("font_size", 13);
            foreach (string state in new[] { "normal", "focus" })
                if (keep.GetThemeStylebox(state).Duplicate() is StyleBox box) { box.ContentMarginTop = box.ContentMarginBottom = 1; box.ContentMarginLeft = box.ContentMarginRight = 3; keep.AddThemeStyleboxOverride(state, box); }
            uint wcid = info.Wcid;
            // After the click that focuses it has put the caret down: typing replaces the number.
            keep.FocusEntered += () => Callable.From(keep.SelectAll).CallDeferred();
            keep.TextSubmitted += _ => keep.ReleaseFocus();
            keep.FocusExited += () =>
            {
                if (keep.IsQueuedForDeletion()) return;
                // Not a number: back to what it was.
                if (keep.Text.Trim() is var text && (text.Length == 0 || int.TryParse(text, out _))) Keep?.Invoke(wcid, text.Length == 0 ? 0 : Math.Max(0, int.Parse(text)));
                Callable.From(Refresh).CallDeferred();
            };
            line.AddChild(keep);
            // Clear of the scroll bar.
            var row = new MarginContainer { MouseFilter = MouseFilterEnum.Pass };
            row.AddThemeConstantOverride("margin_right", 2);
            row.AddChild(line);
            _list.AddChild(row);
            _rows.Add((info, name, have, keep));
        }
        if (rows.Count > 0) return;
        var none = PackArt.Text("You carry no spell components. Press Show all to choose what to keep.", PackArt.Regular, 14, PackArt.Dim);
        none.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _list.AddChild(none);
    }

    private Texture2D? IconOf(SpellComponentInfo info) => _context.Icons?.For(new ItemDetails { IconId = info.Icon });
}
