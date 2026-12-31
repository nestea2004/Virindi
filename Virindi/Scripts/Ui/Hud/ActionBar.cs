using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The main action bar: twelve square slots bound to the keys 1..9, 0, - and =. Slots show a
/// caption or an icon; clicks, right-clicks and drops are reported by index for a controller
/// to act on. A spell bar can hold more spells than there are slots: the slots are a window
/// (<see cref="Offset"/>) onto its <see cref="Total"/> spells, scrolled with the arrows on the right or by
/// moving the selection. One spell can be <see cref="SelectedIndex"/> (teal edge), its name written over the
/// slots (<see cref="NameOf"/>); the wheel over the
/// slots moves the selection, over the picker it changes bar. While an action is under way the
/// slots show a clockwise swipe (<see cref="SetSwipe"/>); slots can be tinted when their action
/// can't be used (<see cref="SetSlotState"/>). A wielded caster's own spell has a slot of its own at the
/// left end (<see cref="SetCasterSlot"/>), there on every bar and never scrolled. The key hints follow the player's keybindings.
/// </summary>
public partial class ActionBar : PanelContainer
{
    public const int SlotCount = 12;
    /// <summary>The default keys, shown until the keybindings are read.</summary>
    public static readonly string[] KeyHints = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=" };

    private readonly Slot[] _slots = new Slot[SlotCount];

    public ActionBar()
    {
        // The ACUI Shortcut Menu's thin-border panel on the stone ground, slots on the ACUI slot pieces.
        AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: 6));

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 2);
        AddChild(column);

        // The selected spell's name. The line stays when nothing is selected, so the bar keeps its height.
        _nameLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _nameLabel.AddThemeFontSizeOverride("font_size", 14);
        column.AddChild(_nameLabel);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 4);
        column.AddChild(row);

        // Bar picker: up / number / down, to the left of the slots. The wheel over the bar works too.
        var picker = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(22, 0) };
        picker.AddThemeConstantOverride("separation", 0);
        row.AddChild(picker);
        picker.AddChild(Arrow("up", -1));
        _pageLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, TooltipText = "Spell bar (mouse wheel over the bar, or the arrows)\nClick: save your spell bars, or load saved ones", MouseFilter = MouseFilterEnum.Pass, MouseDefaultCursorShape = CursorShape.PointingHand };
        _pageLabel.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            SavedBarsRequested?.Invoke();
            AcceptEvent();
        };
        _pageLabel.AddThemeFontSizeOverride("font_size", 14);
        _pageLabel.AddThemeColorOverride("font_color", HudArt.Gold);
        picker.AddChild(_pageLabel);
        picker.AddChild(Arrow("down", 1));
        Page = 0;

        // The wielded caster's own spell, set apart from the bar's spells by a line with 12 px on either side (the row's own 4 included).
        _casterSlot = new Slot(46);
        _casterSlot.Pressed += () => SelectedIndex = CasterSpell.Index;
        _casterSlot.Scrolled += StepSelection;
        _casterGroup = new HBoxContainer { Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _casterGroup.AddThemeConstantOverride("separation", 0);
        _casterGroup.AddChild(_casterSlot);
        var divider = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        divider.AddThemeConstantOverride("margin_left", 12);
        divider.AddThemeConstantOverride("margin_right", 8);
        divider.AddChild(new ColorRect { Color = HudArt.ThinLine, CustomMinimumSize = new Vector2(1, 0), MouseFilter = MouseFilterEnum.Ignore });
        _casterGroup.AddChild(divider);
        row.AddChild(_casterGroup);

        for (int i = 0; i < SlotCount; i++)
        {
            int index = i;
            var slot = new Slot(46, KeyHints[i]) { AcceptsDrop = data => AcceptsDrop?.Invoke(data) ?? false };
            slot.Pressed += () => SlotPressed?.Invoke(index);
            slot.Cleared += () => SlotCleared?.Invoke(index);
            slot.Dropped += data => SlotDropped?.Invoke(index, data);
            slot.Scrolled += StepSelection;
            _slots[i] = slot;
            row.AddChild(slot);
        }

        // Scrolling, mirroring the bar picker on the left: arrows, the range shown, and a slim
        // track with the window's place on the bar. Only there when the bar outgrows its slots.
        _scroll = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(40, 0), MouseFilter = MouseFilterEnum.Pass };
        _scroll.AddThemeConstantOverride("separation", 2);
        row.AddChild(_scroll);
        var arrows = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        arrows.AddThemeConstantOverride("separation", 2);
        _scroll.AddChild(arrows);
        _back = ScrollArrow("left", -SlotCount);
        _forward = ScrollArrow("right", SlotCount);
        arrows.AddChild(_back);
        arrows.AddChild(_forward);
        _rangeLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Pass };
        _rangeLabel.AddThemeFontSizeOverride("font_size", 12);
        _rangeLabel.AddThemeColorOverride("font_color", HudArt.Gold);
        _scroll.AddChild(_rangeLabel);
        _track = new ScrollTrack { CustomMinimumSize = new Vector2(34, 4), SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Pass };
        _scroll.AddChild(_track);
        UpdateRange();
        UpdateSelection();
    }

    public override void _EnterTree()
    {
        Keybinds.Changed += UpdateKeyHints;
        UpdateKeyHints();
    }

    public override void _ExitTree() => Keybinds.Changed -= UpdateKeyHints;

    /// <summary>
    /// Relabels the slots from the current bindings of the action bar keys. The keys go by bar
    /// position (1 is the bar's first spell), so a scrolled slot shows its spell's key, or none.
    /// </summary>
    private void UpdateKeyHints()
    {
        for (int i = 0; i < SlotCount; i++) _slots[i].KeyHint = _offset + i < SlotCount ? KeyHintOf(_offset + i) : "";
    }

    /// <summary>
    /// Slot <paramref name="slot"/>'s key as the corner shows it: short, WoW-style ("s1" for
    /// Shift+1, "c2", "a3", "N5" for keypad 5, "M4" for mouse 4); empty when unbound.
    /// </summary>
    public static string KeyHintOf(int slot)
    {
        string label;
        try { label = Keybinds.Label(GameAction.ActionBar(slot + 1)); }
        catch (Exception) { return KeyHints[slot]; } // no input map yet
        return Shorten(label);
    }

    /// <summary>Abbreviates a key label to fit the slot corner.</summary>
    public static string Shorten(string label) => label
        .Replace("Ctrl+", "c").Replace("Shift+", "s").Replace("Alt+", "a")
        .Replace("Keypad ", "N").Replace("Kp ", "N").Replace("Mouse ", "M")
        .Replace("Middle M", "MM").Replace("Wheel Up", "WU").Replace("Wheel Down", "WD");

    private readonly Slot _casterSlot;
    private readonly HBoxContainer _casterGroup;

    /// <summary>Whether the wielded caster has a spell of its own on show.</summary>
    public bool HasCasterSpell => _casterGroup.Visible;

    /// <summary>Shows the wielded caster's own spell at the left end of the bar.</summary>
    public void SetCasterSlot(Texture2D? icon, string caption, string tooltip, Func<Control?>? card)
    {
        _casterSlot.Icon = icon;
        _casterSlot.Caption = icon is null ? caption : "";
        _casterSlot.TooltipText = tooltip;
        _casterSlot.TooltipFactory = card;
        ShowCasterGroup(true);
        UpdateSelection();
    }

    /// <summary>Shows or hides the caster's slot. The bar is centred, so it shifts by half the slot's width: it grows to the right, clear of the chat.</summary>
    private void ShowCasterGroup(bool show)
    {
        if (show == _casterGroup.Visible) return;
        _casterGroup.Visible = show;
        float shift = (show ? 1 : -1) * Mathf.Round((_casterGroup.GetCombinedMinimumSize().X + 4) / 2);
        OffsetLeft += shift;
        OffsetRight += shift;
    }

    /// <summary>Takes the caster's slot away (no caster in hand, or one with no spell).</summary>
    public void ClearCasterSlot()
    {
        ShowCasterGroup(false);
        if (_selectedIndex == CasterSpell.Index) _selectedIndex = -1;
        UpdateSelection();
    }

    /// <summary>Moves the selection along the caster's spell and every spell on the bar, coming round at the ends.</summary>
    public void StepSelection(int step) => SelectedIndex = CasterSpell.Step(SelectedIndex, step, Total, HasCasterSpell, Offset);

    private readonly VBoxContainer _scroll;
    private readonly BaseButton _back, _forward;
    private readonly ScrollTrack _track;
    private readonly Label _rangeLabel;
    private int _total, _offset;

    /// <summary>How many spells the shown bar holds (may be more than <see cref="SlotCount"/>).</summary>
    public int Total
    {
        get => _total;
        set
        {
            _total = Math.Max(0, value);
            _selectedIndex = Math.Min(_selectedIndex, _total - 1);
            SetOffset(_offset, notify: false);
            UpdateSelection();
        }
    }

    /// <summary>The bar position the first slot shows. It may run one past the last spell, so there is always an empty slot to drop a new spell on.</summary>
    public int Offset
    {
        get => _offset;
        set => SetOffset(value, notify: true);
    }

    /// <summary>The slots now show different spells (scrolled): refill them.</summary>
    public event Action? ViewChanged;

    private void SetOffset(int value, bool notify)
    {
        int max = Math.Max(0, _total - SlotCount + 1);
        int offset = Math.Clamp(value, 0, max);
        bool changed = offset != _offset;
        _offset = offset;
        UpdateRange();
        if (changed)
        {
            UpdateKeyHints();
            UpdateSelection();
            if (notify) ViewChanged?.Invoke();
        }
    }

    private void UpdateRange()
    {
        int first = _offset + 1, last = Math.Min(_total, _offset + SlotCount);
        _scroll.Visible = _total >= SlotCount; // fits (with a free slot to drop on): nothing to scroll
        _rangeLabel.Text = $"{first}–{last}";
        _scroll.TooltipText = $"Spells {first}–{last} of {_total} on this bar";
        int max = Math.Max(0, _total - SlotCount + 1);
        _back.Disabled = _offset <= 0;
        _forward.Disabled = _offset >= max;
        _track.Set(_offset, Math.Min(SlotCount, _total), Math.Max(_total, 1));
    }

    private BaseButton ScrollArrow(string direction, int step)
    {
        var b = HudArt.ArrowButton(direction, new Vector2(18, 16));
        b.TooltipText = step < 0 ? "Earlier spells on this bar" : "Later spells on this bar";
        b.Pressed += () => Offset += step;
        return b;
    }

    /// <summary>A thin bar with a gold thumb: which part of the spell bar the slots show.</summary>
    private sealed partial class ScrollTrack : Control
    {
        private float _start, _length = 1;

        public void Set(int offset, int shown, int total)
        {
            _start = (float)offset / total;
            _length = Math.Clamp((float)shown / total, 0.08f, 1f);
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            DrawRect(new Rect2(Vector2.Zero, size), new Color(0, 0, 0, 0.6f));
            DrawRect(new Rect2(Vector2.Zero, size), HudArt.ThinLine with { A = 0.7f }, filled: false, width: 1);
            float x = Math.Min(_start, 1 - _length) * size.X;
            DrawRect(new Rect2(x, 0, _length * size.X, size.Y), HudArt.Gold);
        }
    }

    /// <summary>The slot showing bar position <paramref name="index"/>, or -1 when it is scrolled out of view. The caster's spell is its own slot.</summary>
    public int SlotOf(int index) => index == CasterSpell.Index ? index : index >= _offset && index < _offset + SlotCount ? index - _offset : -1;

    public const int PageCount = 8;
    private readonly Label _pageLabel;
    private int _page;

    /// <summary>Which spell bar is shown (0-based); setting it raises <see cref="PageChanged"/> only when it changes.</summary>
    public int Page
    {
        get => _page;
        set
        {
            int page = ((value % PageCount) + PageCount) % PageCount;
            bool changed = page != _page;
            _page = page;
            _pageLabel.Text = (page + 1).ToString();
            if (!changed) return;
            // A new bar starts at its beginning, nothing selected (the caster's spell is on every bar, so it stays).
            if (_selectedIndex != CasterSpell.Index) _selectedIndex = -1;
            _offset = 0;
            PageChanged?.Invoke(page);
        }
    }

    /// <summary>The bar's number was clicked: open the saved spell bars.</summary>
    public event Action? SavedBarsRequested;

    /// <summary>The shown spell bar changed (0-based).</summary>
    public event Action<int>? PageChanged;

    private BaseButton Arrow(string direction, int step)
    {
        var b = HudArt.ArrowButton(direction, new Vector2(22, 16));
        b.Pressed += () => Page += step;
        return b;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } m && m.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            Page += m.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            AcceptEvent();
        }
    }

    /// <summary>A slot was clicked (0-based index).</summary>
    public event Action<int>? SlotPressed;
    /// <summary>A slot was right-clicked.</summary>
    public event Action<int>? SlotCleared;
    /// <summary>A drag payload was dropped on a slot.</summary>
    public event Action<int, Variant>? SlotDropped;

    /// <summary>Which drag payloads the slots accept; null accepts nothing.</summary>
    public Func<Variant, bool>? AcceptsDrop { get; set; }

    /// <summary>Puts a caption in slot <paramref name="index"/> (0-based); an empty string clears it.</summary>
    public void SetSlot(int index, string label) => _slots[index].Caption = label;

    /// <summary>Fills slot <paramref name="index"/> with an icon (or caption when there is no icon) and a tooltip; nulls clear it.</summary>
    public void SetSlot(int index, Texture2D? icon, string caption, string tooltip)
    {
        var slot = _slots[index];
        slot.Icon = icon;
        slot.Caption = icon is null ? caption : "";
        slot.TooltipText = tooltip;
    }

    private int _selectedIndex = -1;

    /// <summary>
    /// The selected spell's position on the bar (teal edge), <see cref="CasterSpell.Index"/> for the
    /// wielded caster's own spell, or -1. Selecting one scrolled out of
    /// view scrolls the slots to it.
    /// </summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            _selectedIndex = value == CasterSpell.Index && HasCasterSpell ? value : Math.Clamp(value, -1, _total - 1);
            if (_selectedIndex >= 0 && SlotOf(_selectedIndex) < 0)
                Offset = _selectedIndex < _offset ? _selectedIndex : _selectedIndex - SlotCount + 1;
            UpdateSelection();
        }
    }

    /// <summary>The name of the spell at a bar position, which may be scrolled out of view.</summary>
    public Func<int, string>? NameOf { get; set; }

    private readonly Label _nameLabel;

    private void UpdateSelection()
    {
        string name = _selectedIndex != -1 ? NameOf?.Invoke(_selectedIndex) ?? "" : "";
        _nameLabel.Text = name.Length > 0 ? name : "No spell selected";
        _nameLabel.AddThemeColorOverride("font_color", name.Length > 0 ? HudArt.Gold : HudArt.Gold with { A = 0.45f });
        int slot = _selectedIndex >= 0 ? SlotOf(_selectedIndex) : -1;
        for (int i = 0; i < SlotCount; i++) _slots[i].Selected = i == slot;
        _casterSlot.Selected = _selectedIndex == CasterSpell.Index;
    }

    /// <summary>Gold-edges one slot (-1 for none, <see cref="CasterSpell.Index"/> for the caster's), e.g. the spell being cast.</summary>
    public void SetActive(int index)
    {
        _casterSlot.Highlighted = index == CasterSpell.Index;
        for (int i = 0; i < SlotCount; i++) _slots[i].Highlighted = i == index;
    }

    /// <summary>Dims the bar while an action is under way (with no time to show; <see cref="SetSwipe"/> shows one).</summary>
    public bool Busy
    {
        set => Modulate = value ? new Color(0.55f, 0.55f, 0.55f) : Colors.White;
    }

    /// <summary>Every slot's busy swipe: the share of the busy time left, 0..1 (0 clears it).</summary>
    public void SetSwipe(float remaining)
    {
        foreach (var slot in _slots) slot.Swipe = remaining;
        _casterSlot.Swipe = remaining;
    }

    /// <summary>Tints slot <paramref name="index"/> (0-based) for whether its action can be used.</summary>
    public void SetSlotState(int index, SlotState state) => _slots[index].State = state;

    /// <summary>The hover card for slot <paramref name="index"/>; null shows its plain tooltip text.</summary>
    public void SetSlotTooltip(int index, Func<Control?>? factory) => _slots[index].TooltipFactory = factory;

    /// <summary>A short pulse on slot <paramref name="index"/> (-1 for none), as when its key is pressed.</summary>
    public void FlashSlot(int index)
    {
        if (index >= 0 && index < SlotCount) _slots[index].Flash();
    }
}
