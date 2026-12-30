using System;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using Godot;
using Virindi.Effects;
using Virindi.Ui.Inventory;
using Virindi.World;

namespace Virindi.Ui.Barber;

/// <summary>
/// The barber's window: your character at the left as they would look (drag to turn, Face or
/// Body), and at the right skin, hair, eyes, nose and mouth to step through. Nothing changes until Accept.
/// </summary>
public partial class BarberWindow : FramelessWindow
{
    private const int Width = 660, Height = 548, Side = 18, Top = 48;
    private static readonly Rect2 Picture = new(Side, Top, 270, 428);
    private static readonly (BarberFeature Feature, string Name)[] Rows =
    [
        (BarberFeature.Skin, "Skin"), (BarberFeature.HairStyle, "Hair style"), (BarberFeature.HairColour, "Hair colour"),
        (BarberFeature.HairShade, "Hair shade"), (BarberFeature.EyeColour, "Eye colour"), (BarberFeature.Eyes, "Eyes"),
        (BarberFeature.Nose, "Nose"), (BarberFeature.Mouth, "Mouth"),
    ];

    private readonly ModelCache? _models;
    private readonly VBoxContainer _rows = new();
    private readonly Label _status;
    private readonly Button _accept, _face, _body, _random, _over;
    private readonly Node3D _turntable = new() { Rotation = new Vector3(0, Mathf.Pi, 0) };
    private readonly Camera3D _camera = new() { Fov = 32, Near = 0.02f };
    private ObjectMarker? _marker;
    private BarberDraft? _draft;
    private WorldObject? _me;
    private readonly EffectResources? _effects;
    private Vector3 _head = new(0, 1.65f, 0); // the middle of the head
    private float _headSize = 0.25f;
    private bool _turning, _closeUp = true, _asked;

    /// <summary>Accept was pressed on this look.</summary>
    public event Action<BarberDraft>? Accepted;

    public BarberWindow(ModelCache? models, EffectResources? effects = null)
    {
        _models = models;
        _effects = effects;
        Name = "Barber";
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));
        Line("Barber", PackArt.Bold, 16, PackArt.Name, new Rect2(Side, 11, 300, 21));

        AddPicture();
        _face = Button("Face", new Rect2(Side, 490, 130, 34), () => Look(true));
        _body = Button("Body", new Rect2(Side + 140, 490, 130, 34), () => Look(false));

        _rows.Position = new Vector2(308, Top);
        _rows.Size = new Vector2(Width - Side - 308, 0);
        _rows.AddThemeConstantOverride("separation", 6);
        AddChild(_rows);
        _status = Line("", PackArt.Regular, 14, PackArt.Dim, new Rect2(308, 396, Width - Side - 308, 42));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        const int Half = 162;
        _random = Button("Random", new Rect2(308, 446, Half, 34), () => _draft?.Randomize());
        _random.TooltipText = "A look at random";
        _over = Button("Start over", new Rect2(308 + Half + 10, 446, Half, 34), () => _draft?.Reset());
        _over.TooltipText = "Back to how you look now";
        _accept = Button("Accept", new Rect2(308, 490, Half, 34), () =>
        {
            if (_draft is not { } d || _asked) return;
            _asked = true;
            Refresh();
            Accepted?.Invoke(d);
        });
        Button("Cancel", new Rect2(308 + Half + 10, 490, Half, 34), Close);
    }

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, 36);
        DrawRect(Picture, new Color(0.02f, 0.02f, 0.03f, 0.9f));
    }

    protected override void DrawOver(CanvasItem canvas)
    {
        canvas.DrawRect(Picture.Grow(-1), new Color(0.32f, 0.26f, 0.17f), filled: false, width: 1);
        PackArt.DrawFrame(canvas, Size);
    }

    /// <summary>Opens on a character as they look now.</summary>
    public void Open(BarberDraft draft, WorldObject me)
    {
        _draft = draft;
        _me = me;
        _asked = false;
        _turntable.Rotation = new Vector3(0, Mathf.Pi, 0);
        draft.Changed += () => { if (_draft == draft) Refresh(); };
        Visible = true;
        MoveToFront();
        Refresh();
        Look(true);
    }

    public void Close() => OnClosePressed();

    /// <summary>No answer: the server ignores a look it doesn't allow, and the barber has moved on.</summary>
    public void Refused()
    {
        if (!Visible) return;
        _status.Text = "The barber didn't answer. Close this and speak to the barber again.";
        _status.AddThemeColorOverride("font_color", new Color(1f, 0.55f, 0.4f));
    }

    private void Refresh()
    {
        if (_draft is not { } draft) return;
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        foreach (var (feature, name) in Rows)
            if (draft.Choices(feature) > 0) _rows.AddChild(StepRow(draft, feature, name));
        if (draft.SpecialName is { } special)
        {
            var check = Acpp.Check(special);
            check.SetPressedNoSignal(draft.Special);
            check.Disabled = _asked;
            check.Toggled += draft.SetSpecial;
            _rows.AddChild(check);
        }
        _accept.Disabled = _asked || !draft.IsChanged;
        _random.Disabled = _asked;
        _over.Disabled = _asked || !draft.IsChanged;
        _status.Text = _asked ? "Waiting for the barber..." : draft.IsChanged ? "" : "Choose a new look, then press Accept.";
        _status.AddThemeColorOverride("font_color", PackArt.Dim);
        ShowLook();
    }

    private HBoxContainer StepRow(BarberDraft draft, BarberFeature feature, string name)
    {
        bool can = !_asked && draft.Choices(feature) > 1;
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 32) };
        row.AddThemeConstantOverride("separation", 4);
        var label = PackArt.Text(name, PackArt.Regular, 15, PackArt.Ink, shadow: 1);
        label.CustomMinimumSize = new Vector2(104, 0);
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(label);
        row.AddChild(Arrow("page_arrow_left", "Previous", -1));
        var shown = PackArt.Text(draft.Describe(feature), PackArt.Regular, 15, PackArt.Name, shadow: 1);
        shown.HorizontalAlignment = HorizontalAlignment.Center;
        shown.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        shown.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(shown);
        row.AddChild(Arrow("page_arrow_right", "Next", 1));
        return row;

        AcuiButton Arrow(string art, string tip, int by)
        {
            var b = new AcuiButton(art, 26) { Disabled = !can, TooltipText = tip };
            b.Pressed += () => draft.Step(feature, by);
            return b;
        }
    }

    // ------------------------------------------------------------------ the picture

    private void AddPicture()
    {
        var container = new SubViewportContainer
        {
            Stretch = true, MouseFilter = MouseFilterEnum.Stop, TooltipText = "Drag to turn. Scroll for face or body.",
            Position = Picture.Position + Vector2.One, Size = Picture.Size - 2 * Vector2.One,
        };
        container.GuiInput += OnPictureInput;
        AddChild(container);
        var viewport = new SubViewport { OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X };
        container.AddChild(viewport);
        viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.85f, 0.8f, 0.75f), AmbientLightEnergy = 0.55f,
            },
        });
        viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, 25, 0), LightEnergy = 1.1f });
        viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-10, 200, 0), LightEnergy = 0.35f, LightColor = new Color(0.6f, 0.7f, 1f) });
        viewport.AddChild(_turntable);
        viewport.AddChild(_camera);
    }

    private void ShowLook()
    {
        if (_models is null || _me is not { } me || _draft is not { } draft) return;
        var (setup, look) = draft.Dress(me.Appearance);
        var old = _marker;
        // A copy without a position, so it stands at the origin of this little world.
        var copy = new WorldObject(me.Guid) { Name = "", SetupId = setup, MotionTableId = draft.MotionTable ?? me.MotionTableId, Appearance = look, Scale = me.Scale, Type = me.Type };
        _marker = new ObjectMarker(copy, false, _models);
        _turntable.AddChild(_marker);
        foreach (var label in _marker.FindChildren("*", nameof(Label3D), recursive: true, owned: false)) ((Label3D)label).Visible = false;
        old?.QueueFree();
        // A crown or flames are effects of the model, not part of it.
        if (_effects is not null && _models.Library.GetSetup(setup) is { DefaultScript: not 0 } s) _marker.EnsureEffects(_effects).Play(s.DefaultScript);
        if (_marker.PartBounds(draft.HeadPart) is { } head) (_head, _headSize) = (new Vector3(0, head.GetCenter().Y, 0), Mathf.Clamp(head.Size.Y, 0.2f, 0.8f));
        Look(_closeUp);
    }

    private void Look(bool closeUp)
    {
        _closeUp = closeUp;
        _face.Disabled = closeUp;
        _body.Disabled = !closeUp;
        float top = _head.Y + _headSize;
        var centre = closeUp ? _head - new Vector3(0, _headSize * 0.25f, 0) : new Vector3(0, top * 0.5f, 0);
        _camera.LookAtFromPosition(centre + new Vector3(0, top * 0.02f, closeUp ? _headSize * 4.6f : top * 2f), centre, Vector3.Up);
    }

    private void OnPictureInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _turning = b.Pressed;
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel) Look(wheel.ButtonIndex == MouseButton.WheelUp);
        else if (e is InputEventMouseMotion m && _turning) _turntable.RotateY(m.Relative.X * 0.01f);
    }

    private Label Line(string text, Font font, int size, Color colour, Rect2 at)
    {
        var label = PackArt.Text(text, font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        AddChild(label);
        return label;
    }

    private Button Button(string text, Rect2 at, Action pressed)
    {
        var b = PackArt.RedButton(text, at.Size);
        b.Position = at.Position;
        b.Pressed += pressed;
        AddChild(b);
        return b;
    }
}
