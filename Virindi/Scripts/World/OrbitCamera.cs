using Godot;

namespace Virindi.World;

/// <summary>
/// Third-person camera that orbits a target: hold the right mouse button to look around,
/// scroll to zoom. It eases toward the target so movement updates don't jerk the view, and
/// swings round behind the character as it turns, until you set an angle of your own with the
/// mouse; the camera-reset key (Numpad 0) puts it back behind you and following again.
/// Scrolling in past the closest zoom, or the first-person key (Numpad .), looks out of the
/// character's own eyes; scrolling out or either key goes back. The numpad's 4, 6, 8 and 2 swing
/// the camera while held and + and - zoom out and in, easing in and out of the movement.
/// </summary>
public partial class OrbitCamera : Camera3D
{
    private float _yaw, _pitch = -0.3f, _distance = 7f;
    private Vector3 _focus;
    private bool _dragging;           // right button held and moved: turning the camera, mouse captured
    private bool _rightHeld;          // right button down, not yet a drag
    private Vector2 _pressedAt;       // where the cursor was, to put it back after a drag
    private float _moved;             // pixels moved since the press
    private const float DragThreshold = 5f;
    private bool _follow = true;      // swinging round behind the character as it turns
    private const float DefaultPitch = -0.3f;
    private const float FollowRate = 4f;   // how quickly it catches up with a turn (1/s)
    private const float FirstPersonFollowRate = 20f; // your own eyes turn with your head
    private const float Closest = 3f, Farthest = 120f;
    private const float EyeHeight = 1.6f;
    private Vector3 _lookedFrom;      // first person: where the character stood when the mouse last turned the view
    private float _lookedHeading;     // and which way it faced

    private static readonly string[] CameraKeys =
        { GameAction.CameraLeft, GameAction.CameraRight, GameAction.CameraUp, GameAction.CameraDown };
    private readonly HashSet<string> _keys = new(); // camera keys held down, pressed while nothing else had the keyboard
    private Key _zoomKey;                           // Numpad + or - held down: these two are not on the Keybinds page
    private Vector3 _swing;                         // the keys' current speed: yaw, pitch (rad/s) and zoom (1/s)
    private const float YawSpeed = 1.8f, PitchSpeed = 1.1f, ZoomSpeed = 1.4f;
    private const float SwingEase = 9f;             // how quickly the keys reach full speed and stop again (1/s)

    public Vector3 Target { get; set; }

    /// <summary>
    /// The game's camera (not a dev viewer's): it starts at Options' Camera distance and follows the
    /// slider, and turns with Options' Mouse sensitivity and Invert mouse Y. The wheel still zooms
    /// in and out from there for the session.
    /// </summary>
    public bool UseSettings { get; init; }

    /// <summary>The right button was pressed and released without turning the camera: a click, at that point on screen.</summary>
    public event Action<Vector2>? RightClicked;

    /// <summary>The character's heading (AC radians, clockwise from north): followed while <see cref="Following"/>.</summary>
    public float TargetHeading { get; set; }

    /// <summary>False once the player has turned the camera by hand, until the camera-reset key.</summary>
    public bool Following => _follow;

    /// <summary>Looking out of the character's own eyes (its body is hidden).</summary>
    public bool FirstPerson { get; private set; }

    /// <summary>Into the character's eyes, looking the way it faces, or back out behind it.</summary>
    public void SetFirstPerson(bool on)
    {
        if (on == FirstPerson) return;
        FirstPerson = on;
        _follow = true;
        _pitch = on ? 0 : DefaultPitch;
        if (on) _yaw = -TargetHeading;
        _reach = 0.1f; // out again: from the head, eased back as after an obstruction
    }

    /// <summary>Points the camera the way the character faces (AC heading, radians clockwise from north).</summary>
    public void FaceHeading(float heading)
    {
        _yaw = -heading;
        TargetHeading = heading;
    }

    /// <summary>Back behind the character at the usual height, following again; the zoom is kept.</summary>
    public void ResetView()
    {
        SetFirstPerson(false);
        _follow = true;
        _pitch = DefaultPitch;
        _swing = Vector3.Zero;
    }

    public override void _Ready()
    {
        Near = 0.05f; // close to walls and furniture when pulled in: keep them from being clipped open
        Far = 2000f;
        Fov = 60f;
        _focus = Target;
        if (UseSettings)
        {
            _distance = GameSettings.Current.CameraDistance;
            Fov = GameSettings.Current.Fov;
            GameSettings.Changed += OnSettingChanged;
            TreeExiting += () => GameSettings.Changed -= OnSettingChanged;
        }
    }

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.CameraDistance) or "*") _distance = GameSettings.Current.CameraDistance;
        if (name is nameof(GameSettings.Fov) or "*") Fov = GameSettings.Current.Fov;
    }

    private float Turn => UseSettings ? 0.005f * GameSettings.Current.MouseSensitivity : 0.005f;
    private float Tilt => UseSettings && GameSettings.Current.InvertY ? -Turn : Turn;

    public override void _UnhandledInput(InputEvent e)
    {
        if (Virindi.Keybinds.Matches(e, Virindi.GameAction.CameraReset))
        {
            ResetView();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (Virindi.Keybinds.Matches(e, Virindi.GameAction.FirstPerson))
        {
            SetFirstPerson(!FirstPerson);
            GetViewport().SetInputAsHandled();
            return;
        }
        foreach (string key in CameraKeys)
        {
            if (!Virindi.Keybinds.Matches(e, key)) continue;
            _keys.Add(key);
            GetViewport().SetInputAsHandled();
            return;
        }
        // Numpad + and -, unless you bound that key to something else.
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.KpAdd or Key.KpSubtract } zoom
            && Virindi.Keybinds.Conflicts(KeyChord.Of(zoom.PhysicalKeycode)).Count == 0)
        {
            _zoomKey = zoom.PhysicalKeycode;
            // Zooming in stops at the closest; pressing again there goes on into the character's eyes.
            if (ZoomsOut(_zoomKey) && FirstPerson) { SetFirstPerson(false); _distance = Closest; }
            else if (!ZoomsOut(_zoomKey) && !FirstPerson && _distance <= Closest) SetFirstPerson(true);
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (e)
        {
            // The mouse is only captured once the button is dragged, so a plain right-click leaves
            // the cursor where it is (and is a click); after a drag the cursor goes back to where it started.
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } b when b.Pressed:
                _rightHeld = true;
                _dragging = false;
                _moved = 0;
                _pressedAt = b.Position;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right }:
                if (_dragging)
                {
                    Input.MouseMode = Input.MouseModeEnum.Visible;
                    Input.WarpMouse(_pressedAt);
                }
                else if (_rightHeld) RightClicked?.Invoke(_pressedAt);
                _rightHeld = _dragging = false;
                break;
            case InputEventMouseMotion m when _rightHeld && !_dragging:
                _moved += m.Relative.Length();
                if (_moved < DragThreshold) break;
                _dragging = true;
                Input.MouseMode = Input.MouseModeEnum.Captured;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                if (_distance <= Closest) SetFirstPerson(true);
                else if (!FirstPerson) _distance = Mathf.Max(Closest, _distance * 0.9f);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                if (FirstPerson) { SetFirstPerson(false); _distance = Closest; }
                else _distance = Mathf.Min(Farthest, _distance * 1.1f);
                break;
            case InputEventMouseMotion m when _dragging:
                if (m.Relative.LengthSquared() > 0) _follow = false; // an angle of the player's own: hold it
                _yaw -= m.Relative.X * Turn;
                _pitch = Mathf.Clamp(_pitch - m.Relative.Y * Tilt, -1.4f, FirstPerson ? 1.4f : 0.3f);
                (_lookedFrom, _lookedHeading) = (Target, TargetHeading);
                break;
        }
    }

    /// <summary>Numpad + zooms out and - in, unless Options' "Invert zoom keys" is on.</summary>
    private static bool ZoomsOut(Key key) => key == Key.KpAdd != GameSettings.Current.InvertZoomKeys;

    /// <summary>Swings and zooms by the held camera keys.</summary>
    private void StepKeys(float dt)
    {
        _keys.RemoveWhere(key => !Virindi.Keybinds.IsPressed(key));
        if (_zoomKey != Key.None && !Input.IsPhysicalKeyPressed(_zoomKey)) _zoomKey = Key.None;
        float Axis(string plus, string minus) => (_keys.Contains(plus) ? 1f : 0f) - (_keys.Contains(minus) ? 1f : 0f);
        // The camera itself goes the way of the key; in first person your eyes do.
        float eyes = FirstPerson ? -1f : 1f;
        var wanted = new Vector3(
            eyes * YawSpeed * Axis(GameAction.CameraRight, GameAction.CameraLeft),
            eyes * PitchSpeed * Axis(GameAction.CameraDown, GameAction.CameraUp),
            _zoomKey == Key.None ? 0 : ZoomsOut(_zoomKey) ? ZoomSpeed : -ZoomSpeed);
        _swing = _swing.Lerp(wanted, 1f - Mathf.Exp(-SwingEase * dt));
        if (wanted == Vector3.Zero && _swing.LengthSquared() < 1e-5f) { _swing = Vector3.Zero; return; }

        _yaw += _swing.X * dt;
        _pitch = Mathf.Clamp(_pitch + _swing.Y * dt, -1.4f, FirstPerson ? 1.4f : Mathf.Max(0.3f, _pitch));
        if (!FirstPerson) _distance = Mathf.Clamp(_distance * Mathf.Exp(_swing.Z * dt), Mathf.Min(Closest, _distance), Farthest);
        if (wanted.X == 0 && wanted.Y == 0) return;
        _follow = false; // an angle of the player's own, as with the mouse
        (_lookedFrom, _lookedHeading) = (Target, TargetHeading);
    }

    /// <summary>The camera's angles and distance, for checks.</summary>
    public (float Yaw, float Pitch, float Distance) View => (_yaw, _pitch, _distance);

    private float _reach = 1f; // fraction of the wanted distance the camera may use

    /// <summary>
    /// How far along <paramref name="offset"/> the camera can sit without being inside anything: a
    /// sphere swept from the head toward the camera against the world layer (terrain, building shells,
    /// indoor cell walls, and the static objects and furniture in them), passing through server objects
    /// (the player's own body, people, creatures, doors). A ray alone slipped past the edges of bookcases
    /// and tables, leaving them filling the screen. Pulls in at once when blocked and eases back out.
    /// </summary>
    private float Clearance(Vector3 from, Vector3 offset)
    {
        float wanted = 1f;
        var space = GetWorld3D()?.DirectSpaceState;
        float length = offset.Length();
        if (space is not null && length > 0.01f)
        {
            float free = FreeDistance(space, from, offset / length, length + Margin);
            wanted = Mathf.Clamp((free - Margin) / length, Mathf.Min(1f, MinDistance / length), 1f);
        }
        float dt = (float)GetProcessDeltaTime();
        // A real obstruction (more than a few cm) snaps in at once, so furniture never fills the view;
        // small changes and the way back out are eased, so bumpy ground doesn't make the view shudder.
        if (wanted < _reach && (_reach - wanted) * length > SnapIn) _reach = wanted;
        else _reach = Mathf.Lerp(_reach, wanted, 1f - Mathf.Exp((wanted < _reach ? -25f : -3f) * dt));
        return _reach;
    }

    private const float Margin = 0.25f;      // kept between the camera's sphere and what it hit (m)
    private const float ProbeRadius = 0.2f;  // the camera's sphere: wider than the near plane's corners
    private const float MinDistance = 0.35f; // never closer to the head than this (m)
    private const float SnapIn = 0.15f;      // pull-ins bigger than this (m) are immediate
    private readonly SphereShape3D _probe = new() { Radius = ProbeRadius };

    /// <summary>
    /// How far (m, up to <paramref name="reach"/>) the camera's sphere can travel from the head along
    /// <paramref name="direction"/> before touching world geometry, skipping server objects' bodies.
    /// </summary>
    private float FreeDistance(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 direction, float reach)
    {
        var exclude = new Godot.Collections.Array<Rid>();
        var motion = direction * reach;
        for (int i = 0; i < 6; i++)
        {
            var sweep = new PhysicsShapeQueryParameters3D
            {
                Shape = _probe, Transform = new Transform3D(Basis.Identity, from), Motion = motion,
                CollisionMask = CollisionCache.WorldLayer, Exclude = exclude,
            };
            var fractions = space.CastMotion(sweep); // [safe, unsafe]; [1, 1] when nothing is in the way
            if (fractions.Length < 2 || fractions[1] >= 1f) return reach;

            // Which body did it touch? Rest the sphere where it first overlaps and ask (the player's
            // own body, overlapping the head from the start, is skipped this way too).
            var touch = new PhysicsShapeQueryParameters3D
            {
                Shape = _probe, Transform = new Transform3D(Basis.Identity, from + motion * fractions[1]),
                CollisionMask = CollisionCache.WorldLayer, Exclude = exclude,
            };
            var rest = space.GetRestInfo(touch);
            if (rest.Count > 0 && InstanceFromId(rest["collider_id"].AsUInt64()) is Node n && IsObject(n))
            {
                exclude.Add(rest["rid"].AsRid());
                continue;
            }
            // Head's sphere already against something (a wall beside the head): fall back to a thin ray.
            if (fractions[1] <= 0f) return RayDistance(space, from, motion, exclude);
            return reach * fractions[0];
        }
        return reach;
    }

    /// <summary>The fallback when the sphere can't start clear (head against a wall): a thin ray.</summary>
    private static float RayDistance(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion, Godot.Collections.Array<Rid> exclude)
    {
        exclude = exclude.Duplicate();
        for (int i = 0; i < 6; i++)
        {
            var query = PhysicsRayQueryParameters3D.Create(from, from + motion, CollisionCache.WorldLayer, exclude);
            query.HitBackFaces = true;
            var hit = space.IntersectRay(query);
            if (hit.Count == 0) return motion.Length();
            if (hit["collider"].AsGodotObject() is Node n && IsObject(n))
            {
                exclude.Add(hit["rid"].AsRid());
                continue;
            }
            return from.DistanceTo(hit["position"].AsVector3()) - ProbeRadius;
        }
        return motion.Length();
    }

    /// <summary>The player's own model, faded out as the camera closes in on the head so it never fills the view.</summary>
    public Func<Node3D?>? Subject { get; set; }

    private float _fade; // the Subject's current transparency

    private void FadeSubject(float distance)
    {
        // Fully visible beyond 1.1 m from the head, gone inside 0.5 m.
        float fade = 1f - Mathf.SmoothStep(0.5f, 1.1f, distance);
        if (fade < 0.01f && _fade < 0.01f) return;
        _fade = fade;
        if (Subject?.Invoke() is not { } subject) return;
        // An object keeps its own fades (a recall's fade-out) as well: it combines them with ours.
        if (subject is ObjectMarker marker) { marker.CameraFade = fade < 0.01f ? 0f : fade; return; }
        // Parts are rebuilt when the appearance changes, so set every frame while fading.
        foreach (var node in subject.FindChildren("*", nameof(MeshInstance3D), owned: false))
            if (node is MeshInstance3D mesh) mesh.Transparency = fade < 0.01f ? 0f : fade;
    }

    /// <summary>A server object's body (people, lifestones, doors): the camera passes through those.</summary>
    private static bool IsObject(Node n)
    {
        for (var at = n; at is not null; at = at.GetParent())
            if (at is ObjectMarker) return true;
        return false;
    }

    public override void _Process(double delta)
    {
        _focus = _focus.Lerp(Target, 1f - Mathf.Exp(-15f * (float)delta));
        StepKeys((float)delta);
        // In first person you can look about while you stand; moving or turning looks ahead again,
        // or you would walk off somewhere other than where you look.
        if (FirstPerson && !_follow && !_dragging && (Target.DistanceTo(_lookedFrom) > 0.5f || Mathf.Abs(Mathf.AngleDifference(TargetHeading, _lookedHeading)) > 0.05f))
            _follow = true;
        if (_follow && !_dragging)
        {
            // Ease round the shorter way to behind the character.
            float error = Mathf.Wrap(-TargetHeading - _yaw, -Mathf.Pi, Mathf.Pi);
            _yaw += error * (1f - Mathf.Exp(-(FirstPerson ? FirstPersonFollowRate : FollowRate) * (float)delta));
        }
        var lookAt = _focus + new Vector3(0, EyeHeight, 0);
        var turned = new Basis(Vector3.Up, _yaw) * new Basis(Vector3.Right, _pitch);
        if (FirstPerson)
        {
            Transform = new Transform3D(turned, lookAt);
            FadeSubject(0);
            return;
        }
        var offset = turned * new Vector3(0, 0, _distance);
        float reach = Clearance(lookAt, offset);
        Position = lookAt + offset * reach;
        LookAt(lookAt, Vector3.Up);
        FadeSubject(_distance * reach);
    }
}
