using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A square button slot on the ACUI slot pieces (empty or filled; ready, hover, held; selected;
/// drop while something it accepts is dragged over it) with an optional key hint in the corner, a centred label
/// and an optional icon. Left-click raises <see cref="Pressed"/>, right-click <see cref="Cleared"/>;
/// drops are accepted when <see cref="AcceptsDrop"/> says so. WoW-style feedback on top of the
/// icon: a clockwise <see cref="Swipe"/> while busy, a tint when it can't be used
/// (<see cref="State"/>), and a brief <see cref="Flash"/> when its key is pressed. Hover shows
/// <see cref="TooltipFactory"/>'s card when set, else the plain tooltip text.
/// </summary>
public partial class Slot : Panel
{
    private readonly Label _label;
    private readonly TextureRect _icon;
    private readonly Label _hint;
    private readonly SlotOverlay _overlay;
    private bool _isHighlighted, _isSelected, _hover, _dropHover;

    public Slot(int size, string keyHint = "")
    {
        CustomMinimumSize = new Vector2(size, size);
        // The frame is drawn in _Draw from the ACUI pieces, under the icon.
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; _dropHover = false; QueueRedraw(); };
        GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left }) QueueRedraw(); };

        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
            TextureFilter = TextureFilterEnum.Nearest,
        };
        _icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 3);
        AddChild(_icon);

        _overlay = new SlotOverlay { MouseFilter = MouseFilterEnum.Ignore };
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 3);
        AddChild(_overlay);

        _label = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _label.AddThemeFontSizeOverride("font_size", 11);
        _label.AddThemeColorOverride("font_color", HudArt.Ink);
        _label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 3);
        AddChild(_label);

        _hint = new Label { Text = keyHint, HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
        _hint.AddThemeFontSizeOverride("font_size", 12);
        _hint.AddThemeColorOverride("font_color", KeyColour);
        _hint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
        _hint.AddThemeConstantOverride("outline_size", 4);
        _hint.AddThemeConstantOverride("line_spacing", 0);
        _hint.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        _hint.GrowHorizontal = GrowDirection.Begin;
        _hint.OffsetRight = -4;
        _hint.OffsetTop = 1;
        AddChild(_hint);
    }

    /// <summary>The key printed in the top-right corner ("1", "s2"); empty hides it.</summary>
    public string KeyHint
    {
        get => _hint.Text;
        set => _hint.Text = value;
    }

    /// <summary>Builds the hover card (e.g. a spell tooltip); null, or a null result, shows <see cref="Control.TooltipText"/> plainly.</summary>
    public Func<Control?>? TooltipFactory { get; set; }

    public override GodotObject? _MakeCustomTooltip(string forText) => TooltipFactory?.Invoke();

    /// <summary>
    /// The share of the busy time still to run, 0..1: that much of the icon is shaded, uncovering
    /// clockwise from twelve o'clock as it falls to 0 (the WoW cooldown swipe).
    /// </summary>
    public float Swipe
    {
        get => _overlay.Swipe;
        set { if (Math.Abs(_overlay.Swipe - value) > 0.001f) { _overlay.Swipe = Math.Clamp(value, 0, 1); _overlay.QueueRedraw(); } }
    }

    /// <summary>Whether the slot's action can be used: tints the icon blue (short of mana) or red (not usable).</summary>
    public SlotState State
    {
        get => _state;
        set
        {
            _state = value;
            _icon.SelfModulate = value switch
            {
                SlotState.Short => new Color(0.42f, 0.50f, 1.0f),
                SlotState.Unusable => new Color(0.85f, 0.25f, 0.22f),
                _ => Colors.White,
            };
            _hint.AddThemeColorOverride("font_color", value == SlotState.Unusable ? new Color(0.95f, 0.3f, 0.25f) : KeyColour);
        }
    }

    private SlotState _state;

    /// <summary>The key label's colour: bright enough to read over any icon (with its outline).</summary>
    private static readonly Color KeyColour = HudArt.Ink with { A = 0.92f };

    /// <summary>An empty slot has nothing to shade or flash.</summary>
    private void UpdateOverlay()
    {
        _overlay.Visible = _icon.Texture is not null || _label.Text != "";
        QueueRedraw(); // empty and filled slots have different pieces
    }

    /// <summary>A brief bright pulse over the icon, as when its key is pressed.</summary>
    public void Flash() => _overlay.StartFlash();

    /// <summary>
    /// Draws the icon at a whole multiple of its size (32 px icons at 1:1 in a 46 px slot), so its
    /// pixels stay even: a non-integer nearest-neighbour stretch doubles some rows and not others.
    /// </summary>
    private void FitIcon()
    {
        if (_icon.Texture is not { } t) return;
        float room = CustomMinimumSize.X - 6;
        int scale = Math.Max(1, (int)(room / Math.Max(t.GetWidth(), t.GetHeight())));
        bool fits = t.GetWidth() <= room && t.GetHeight() <= room;
        _icon.StretchMode = fits ? TextureRect.StretchModeEnum.KeepCentered : TextureRect.StretchModeEnum.KeepAspectCentered;
        _icon.TextureFilter = fits ? TextureFilterEnum.Nearest : TextureFilterEnum.Linear;
        if (fits && scale > 1)
        {
            // Room for an exact 2x (or more): size the rect to it and keep nearest sampling.
            _icon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            var size = new Vector2(t.GetWidth(), t.GetHeight()) * scale;
            _icon.SetAnchorsPreset(LayoutPreset.Center);
            _icon.OffsetLeft = -size.X / 2; _icon.OffsetRight = size.X / 2;
            _icon.OffsetTop = -size.Y / 2; _icon.OffsetBottom = size.Y / 2;
        }
    }

    /// <summary>Left-click on the slot.</summary>
    public event Action? Pressed;
    /// <summary>Right-click on the slot.</summary>
    public event Action? Cleared;
    /// <summary>Something accepted by <see cref="AcceptsDrop"/> was dropped here.</summary>
    public event Action<Variant>? Dropped;

    /// <summary>Whether a drag payload may be dropped on this slot; null accepts nothing.</summary>
    public Func<Variant, bool>? AcceptsDrop { get; set; }

    /// <summary>The text shown in the middle of the slot; empty clears it.</summary>
    public string Caption
    {
        get => _label.Text;
        set { _label.Text = value; UpdateOverlay(); }
    }

    /// <summary>The picture in the slot; null clears it.</summary>
    public Texture2D? Icon
    {
        get => _icon.Texture;
        set
        {
            _icon.Texture = value;
            FitIcon();
            UpdateOverlay();
        }
    }

    /// <summary>Gold edge (e.g. the slot being cast).</summary>
    public bool Highlighted
    {
        set { if (_isHighlighted != value) { _isHighlighted = value; QueueRedraw(); } }
    }

    /// <summary>The ACUI selected look (a blue glow): the selected slot, cast by the cast-selected key (gold wins while casting).</summary>
    public bool Selected
    {
        set { if (_isSelected != value) { _isSelected = value; QueueRedraw(); } }
    }

    public override void _Draw()
    {
        var box = new Rect2(Vector2.Zero, Size);
        bool filled = _icon.Texture is not null || _label.Text != "";
        bool held = _hover && Input.IsMouseButtonPressed(MouseButton.Left);
        // Casting: the gold hover piece with a gold edge over it; else drop, selected, held, hover, ready.
        var look = _isHighlighted ? HudArt.SlotLook.Hover : HudArt.LookOf(_dropHover, _isSelected, _hover, held);
        HudArt.DrawSlot(this, box, filled || _isHighlighted ? HudArt.SlotKind.Filled : HudArt.SlotKind.Empty, look);
        if (_isHighlighted)
        {
            var edge = HudArt.SlotInside(box).Grow(1);
            DrawRect(edge, HudArt.Gold, filled: false, width: 2);
        }
    }

    /// <summary>The mouse wheel turned over the slot: -1 up, +1 down.</summary>
    public event Action<int>? Scrolled;

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } click) return;
        if (click.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) Scrolled?.Invoke(click.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
        else if (click.ButtonIndex == MouseButton.Left) Pressed?.Invoke();
        else if (click.ButtonIndex == MouseButton.Right) Cleared?.Invoke();
        else return;
        AcceptEvent();
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        bool can = AcceptsDrop?.Invoke(data) ?? false;
        if (can != _dropHover) { _dropHover = can; QueueRedraw(); }
        return can;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        _dropHover = false;
        QueueRedraw();
        Dropped?.Invoke(data);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd && _dropHover) { _dropHover = false; QueueRedraw(); }
    }

    /// <summary>Drawn over the icon: the busy swipe and the press flash.</summary>
    private sealed partial class SlotOverlay : Control
    {
        private const double FlashTime = 0.25;
        public float Swipe;
        private double _flash;

        public void StartFlash()
        {
            _flash = FlashTime;
            QueueRedraw();
        }

        public override void _Process(double delta)
        {
            if (_flash <= 0) return;
            _flash -= delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            if (Swipe >= 0.995f) DrawRect(new Rect2(Vector2.Zero, size), new Color(0, 0, 0, 0.62f));
            else if (Swipe > 0.001f)
            {
                // The shaded part runs from the swipe's edge clockwise round to twelve o'clock, cut
                // out of the square. It is drawn as two wedges split at six o'clock: each spans at
                // most half a turn, so each is convex, and its corners are the square's own.
                var c = size / 2;
                float start = -90f + 360f * (1 - Swipe), end = 270f;
                var shade = new Color(0, 0, 0, 0.62f);
                if (start < 90f) Wedge(c, start, 90f, shade);
                Wedge(c, Math.Max(start, 90f), end, shade);
                // A bright line on the swipe's moving edge.
                DrawLine(c, c + ToSquare(Mathf.DegToRad(start), c), new Color(1f, 0.9f, 0.6f, 0.55f), 1.5f);
            }
            if (_flash > 0)
                DrawRect(new Rect2(Vector2.Zero, size), new Color(1f, 0.95f, 0.75f, (float)(0.45 * _flash / FlashTime)));
        }

        /// <summary>The part of the square between two rays from its centre (degrees, clockwise from east; at most 180 apart).</summary>
        private void Wedge(Vector2 c, float from, float to, Color colour)
        {
            if (to - from < 0.01f) return;
            var points = new List<Vector2> { c, c + ToSquare(Mathf.DegToRad(from), c) };
            foreach (float corner in new[] { -45f, 45f, 135f, 225f })
                if (corner > from && corner < to) points.Add(c + ToSquare(Mathf.DegToRad(corner), c));
            points.Add(c + ToSquare(Mathf.DegToRad(to), c));
            DrawColoredPolygon(points.ToArray(), colour);
        }

        /// <summary>The point where a ray from the centre at <paramref name="angle"/> (0 = east, clockwise) meets the square.</summary>
        private static Vector2 ToSquare(float angle, Vector2 half)
        {
            var d = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float k = Math.Min(Math.Abs(d.X) > 1e-5f ? half.X / Math.Abs(d.X) : float.MaxValue, Math.Abs(d.Y) > 1e-5f ? half.Y / Math.Abs(d.Y) : float.MaxValue);
            return d * k;
        }
    }
}

/// <summary>How usable a slot's action is right now.</summary>
public enum SlotState
{
    /// <summary>Usable.</summary>
    Ready,
    /// <summary>Usable but short of a resource (mana): blue tint.</summary>
    Short,
    /// <summary>Can't be used (spell not known): red tint.</summary>
    Unusable,
}
