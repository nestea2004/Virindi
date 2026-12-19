using AcClient.Core.World;
using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Hud;
using Virindi.Ui.Options;
using Virindi.World;

namespace Virindi.Ui.Emotes;

/// <summary>
/// The gesture wheel: the standard emotes (*wave*) in a ring round the mouse, each shown by a
/// small copy of your own character in its pose; the one pointed at acts it out. Hold the key,
/// point and let go; or tap the key and click. The mouse wheel or the arrows turn the page. Esc, the
/// key again, a right-click, the hub or a click outside closes it.
/// </summary>
public partial class GestureWheelUi : CanvasLayer
{
    private const float Hub = 74, Rim = 258, FigureAt = 180, LabelDrop = 50;
    private const int Extent = 2 * ((int)Rim + 8);
    /// <summary>Pixels per metre of the little figures, and how much bigger the one pointed at is.</summary>
    private const float Scale3D = 43, Grow = 1.25f;
    /// <summary>Where in its gesture a waiting figure is held (about the middle shows it best).</summary>
    private const double HeldAt = 0.45;
    /// <summary>A key let go sooner than this was a tap: the wheel stays up for a click.</summary>
    private const double TapSeconds = 0.25;

    private readonly Control _root = new() { Name = "GestureWheel", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
    private readonly Face _face;
    private readonly Labels _labels;
    private readonly HBoxContainer _strip = new() { Alignment = BoxContainer.AlignmentMode.Center };
    private readonly Label _title = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new Vector2(120, 26) };
    private readonly SubViewport _viewport;
    private readonly Node3D _stage = new();
    private readonly List<ObjectMarker> _figures = new();
    private string _look = "";

    private int _page;
    private int? _pointed;
    private bool _held, _forced, _moved;
    private Vector2 _mouseFrom;
    private double _openFor, _replayIn;

    public GestureWheelUi()
    {
        Name = "GestureWheelUi";
        Layer = 4; // over the windows
        _root.Theme = MenuKit.Theme;
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.GuiInput += OnInput;
        AddChild(_root);

        _face = new Face(this) { Size = new Vector2(Extent, Extent), MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.AddChild(_face);

        // All the figures stand in one little world, seen flat so a metre is the same everywhere on the ring.
        _viewport = new SubViewport { Size = new Vector2I(Extent * 2, Extent * 2), OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.9f, 0.86f, 0.8f), AmbientLightEnergy = 0.75f,
            },
        });
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, 25, 0), LightEnergy = 1.1f });
        _viewport.AddChild(_stage);
        _viewport.AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = Extent / Scale3D, Position = new Vector3(0, 0, 12), Far = 30 });
        _root.AddChild(_viewport);
        var picture = new TextureRect { Texture = _viewport.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore };
        picture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _face.AddChild(picture);

        _labels = new Labels(this) { MouseFilter = Control.MouseFilterEnum.Ignore };
        _labels.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _face.AddChild(_labels);

        var back = HudArt.ArrowButton("left", new Vector2(26, 26));
        var on = HudArt.ArrowButton("right", new Vector2(26, 26));
        back.Pressed += () => ShowPage(GestureWheel.Turn(_page, -1));
        on.Pressed += () => ShowPage(GestureWheel.Turn(_page, 1));
        _title.AddThemeColorOverride("font_color", HudArt.Gold);
        _title.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
        _title.AddThemeConstantOverride("outline_size", 4);
        _strip.AddChild(back);
        _strip.AddChild(_title);
        _strip.AddChild(on);
        _root.AddChild(_strip);
    }

    /// <summary>Your character as the server describes it, for the figures; null shows names alone.</summary>
    public Func<WorldObject?>? Character { get; set; }

    /// <summary>The models to draw the figures with.</summary>
    public ModelCache? Models { get; set; }

    /// <summary>A gesture was chosen: its motion command.</summary>
    public event Action<uint>? Chosen;

    public bool IsOpen => _root.Visible;

    private GesturePage Page => GestureWheel.Pages[_page];

    /// <summary>Opens round the mouse, on the page last used.</summary>
    public void Open()
    {
        // Turning the camera: the mouse is hidden and its button must come back to the camera.
        if (IsOpen || Input.MouseMode == Input.MouseModeEnum.Captured || Input.IsMouseButtonPressed(MouseButton.Right)) return;
        Open(_root.GetGlobalMousePosition());
        _held = true;
    }

    private void Open(Vector2 at)
    {
        var screen = _root.GetViewportRect().Size;
        var half = new Vector2(Extent, Extent) / 2;
        var below = new Vector2(0, 34); // the page strip
        at = new Vector2(Mathf.Clamp(at.X, half.X, Math.Max(half.X, screen.X - half.X)), Mathf.Clamp(at.Y, half.Y, Math.Max(half.Y, screen.Y - half.Y - below.Y)));
        _face.Position = (at - half).Round();
        _strip.Size = new Vector2(180, 28);
        _strip.Position = (at + new Vector2(-90, half.Y)).Round();
        _openFor = 0;
        _pointed = null;
        _forced = _moved = false;
        _mouseFrom = _root.GetGlobalMousePosition();
        _root.Visible = true;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Dress();
        ShowPage(_page);
    }

    public void Close()
    {
        if (!IsOpen) return;
        _root.Visible = false;
        _held = false;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        foreach (var figure in _figures) figure.SetProcess(false);
    }

    /// <summary>For the offline preview: open in the middle on a page, with one slice pointed at.</summary>
    public void Demo(int page, int slice)
    {
        _page = GestureWheel.Turn(page, 0);
        Open(_root.GetViewportRect().Size / 2);
        _forced = true;
        Point(slice);
    }

    private void Choose(int? slice)
    {
        uint? motion = slice is { } i && i < Page.Choices.Count ? Page.Choices[i].Motion : null;
        Close();
        if (motion is { } chosen) Chosen?.Invoke(chosen);
    }

    // ------------------------------------------------------------------ input

    /// <summary>Before anything else sees them: Esc and the wheel's own key close it.</summary>
    public override void _Input(InputEvent e)
    {
        if (!IsOpen || _forced) return;
        if (!Keybinds.Matches(e, GameAction.Menu) && !Keybinds.Matches(e, GameAction.GestureWheel)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    private void OnInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } b) return;
        switch (b.ButtonIndex)
        {
            case MouseButton.Left: Choose(Under(reach: Rim)); break;
            case MouseButton.Right: Close(); break;
            case MouseButton.WheelUp: ShowPage(GestureWheel.Turn(_page, -1)); break;
            case MouseButton.WheelDown: ShowPage(GestureWheel.Turn(_page, 1)); break;
        }
        _root.AcceptEvent();
    }

    /// <summary>The slice under the mouse, counting no further out than <paramref name="reach"/>.</summary>
    private int? Under(float reach)
    {
        if (_strip.GetGlobalRect().HasPoint(_root.GetGlobalMousePosition())) return null;
        var from = _face.GetLocalMousePosition() - _face.Size / 2;
        return GestureWheel.SliceAt(from.X, from.Y, Page.Choices.Count, Hub, reach);
    }

    public override void _Notification(int what)
    {
        // The key's release would go to the other window.
        if (what == NotificationApplicationFocusOut && !_forced) Close();
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        _openFor += delta;
        if (!_forced)
        {
            // With the key held, a flick past the rim still counts by its direction.
            // Near the screen's edge the wheel opens beside the mouse: nothing is pointed at until it moves.
            _moved |= _root.GetGlobalMousePosition().DistanceTo(_mouseFrom) > 12;
            Point(_moved ? Under(_held ? float.PositiveInfinity : Rim) : null);
            if (_held && !Keybinds.IsPressed(GameAction.GestureWheel))
            {
                _held = false;
                if (_openFor >= TapSeconds || _pointed is not null) { Choose(_pointed); return; }
            }
        }
        if (_pointed is { } i && i < _figures.Count && (_replayIn -= delta) <= 0)
            _replayIn = _figures[i].ActGesture(Page.Choices[i].Motion) + 0.35;
    }

    // ------------------------------------------------------------------ the ring

    private void ShowPage(int page)
    {
        _page = page;
        _pointed = null;
        _title.Text = Page.Title;
        for (int i = 0; i < _figures.Count; i++)
        {
            _figures[i].Visible = i < Page.Choices.Count;
            if (_figures[i].Visible) Pose(i, pointed: false);
            else _figures[i].SetProcess(false);
        }
        Redraw();
    }

    private void Point(int? slice)
    {
        if (slice == _pointed) return;
        if (_pointed is { } was) Pose(was, pointed: false);
        _pointed = slice;
        _replayIn = 0;
        if (slice is { } now) Pose(now, pointed: true);
        Redraw();
    }

    private void Redraw()
    {
        _face.QueueRedraw();
        _labels.QueueRedraw();
    }

    /// <summary>Puts a figure on its slice: held in its gesture, or bigger and about to act it out.</summary>
    private void Pose(int i, bool pointed)
    {
        if (i >= _figures.Count || i >= Page.Choices.Count) return;
        var figure = _figures[i];
        var (x, y) = GestureWheel.Direction(i, Page.Choices.Count);
        float size = FigureScale(figure) * (pointed ? Grow : 1);
        // Feet just above the name.
        figure.Position = new Vector3(x * FigureAt, -(y * FigureAt + LabelDrop - 14), 0) / Scale3D;
        figure.Scale = Vector3.One * size;
        if (!pointed) figure.HoldGesture(Page.Choices[i].Motion, HeldAt);
    }

    /// <summary>Every race the same height on the wheel (a Lugian would fill two slices).</summary>
    private static float FigureScale(ObjectMarker figure) => 1.9f / Math.Max(figure.PickHeight, 0.5f);

    /// <summary>Makes the figures, again only when your character's look has changed.</summary>
    private void Dress()
    {
        if (Models is null || Character?.Invoke() is not { SetupId: not 0 } me) return;
        string look = $"{me.SetupId}:{me.MotionTableId}:{me.Appearance?.GetHashCode()}";
        if (look == _look && _figures.Count > 0) return;
        _look = look;
        foreach (var old in _figures) old.QueueFree();
        _figures.Clear();
        int most = GestureWheel.Pages.Max(p => p.Choices.Count);
        for (int i = 0; i < most; i++)
        {
            // Copies without a position, name or sound of their own.
            var copy = new WorldObject(0) { Name = $"Gesture {i}", SetupId = me.SetupId, MotionTableId = me.MotionTableId, Appearance = me.Appearance!, Scale = me.Scale, Type = me.Type };
            var figure = new ObjectMarker(copy, false, Models) { Silent = true };
            figure.HideName();
            figure.Rotation = new Vector3(0, Mathf.Pi - 0.35f, 0); // facing you, turned a little
            _stage.AddChild(figure);
            _figures.Add(figure);
        }
    }

    /// <summary>The ring under the figures: dark slices, the one pointed at lit, gold rims.</summary>
    private sealed partial class Face(GestureWheelUi wheel) : Control
    {
        public override void _Draw()
        {
            var centre = Size / 2;
            int count = wheel.Page.Choices.Count;
            DrawCircle(centre, Rim, HudArt.Ground with { A = 0.86f }, antialiased: true);
            float step = Mathf.Tau / count;
            if (wheel._pointed is { } on)
            {
                float from = on * step - step / 2 - Mathf.Pi / 2;
                const int Steps = 16;
                var points = new Vector2[2 * (Steps + 1)];
                var colours = new Color[points.Length];
                for (int i = 0; i <= Steps; i++)
                {
                    var way = Vector2.FromAngle(from + step * i / Steps);
                    points[i] = centre + way * Rim;
                    points[^(i + 1)] = centre + way * Hub;
                    colours[i] = HudArt.BevelGold with { A = 0.50f };
                    colours[^(i + 1)] = HudArt.BevelGold with { A = 0.12f };
                }
                DrawPolygon(points, colours);
            }
            for (int i = 0; i < count; i++)
            {
                var way = Vector2.FromAngle(i * step - step / 2 - Mathf.Pi / 2);
                DrawLine(centre + way * Hub, centre + way * Rim, HudArt.ThinLine with { A = 0.45f }, 1, antialiased: true);
            }
            DrawCircle(centre, Hub, HudArt.Ground with { A = 0.92f }, antialiased: true);
            HudArt.DrawBevelRing(this, centre, Hub, 2);
            HudArt.DrawBevelRing(this, centre, Rim, 3);
        }
    }

    /// <summary>Over the figures: each gesture's name, and in the hub the one pointed at or how to use the wheel.</summary>
    private sealed partial class Labels(GestureWheelUi wheel) : Control
    {
        public override void _Draw()
        {
            var centre = Size / 2;
            var font = GetThemeDefaultFont();
            var choices = wheel.Page.Choices;
            for (int i = 0; i < choices.Count; i++)
            {
                var (x, y) = GestureWheel.Direction(i, choices.Count);
                bool on = wheel._pointed == i;
                Centred(font, centre + new Vector2(x, y) * FigureAt + new Vector2(0, LabelDrop), choices[i].Name, 12, on ? HudArt.Gold : HudArt.Ink);
            }
            if (wheel._pointed is { } pointed) Centred(font, centre + new Vector2(0, 6), choices[pointed].Name, 16, HudArt.Gold);
            else
            {
                Centred(font, centre + new Vector2(0, -8), "Gestures", 16, HudArt.Gold);
                Centred(font, centre + new Vector2(0, 12), "Scroll to turn", 11, HudArt.InkMuted);
                Centred(font, centre + new Vector2(0, 27), "the page", 11, HudArt.InkMuted);
            }
        }

        private void Centred(Font font, Vector2 at, string text, int size, Color colour)
        {
            float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
            HudArt.DrawOutlined(this, font, (at - new Vector2(width / 2, 0)).Round(), text, size, colour);
        }
    }
}
