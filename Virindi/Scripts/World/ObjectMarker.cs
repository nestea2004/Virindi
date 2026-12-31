using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using AcClient.Core.World.Movement;
using AcClient.Core.Messages;
using Godot;
using Virindi.Audio;
using Virindi.Effects;
using AcClient.Core.Dat.Sound;
using SysQuaternion = System.Numerics.Quaternion;

namespace Virindi.World;

/// <summary>
/// An object in the world: its real model from the dats, one mesh per part so it can be dressed
/// (<see cref="SetAppearance"/>) and animated (<see cref="SetMotion"/>), or a coloured shape by
/// kind when it has none, with a floating name for anything you would want to read (people,
/// creatures, portals). Meshes and materials come from the shared caches.
/// </summary>
public partial class ObjectMarker : Node3D
{
    private static readonly Dictionary<Color, StandardMaterial3D> Materials = new();

    private readonly ModelCache _models;
    private readonly Node3D _body = new() { Name = "Body" };
    private readonly Setup? _setup;
    private readonly IReadOnlyList<uint> _setupParts = [];
    private readonly IReadOnlyList<PartFrame> _rest = [];
    private Label3D? _nameplate;

    private bool _targeted, _hovered;

    /// <summary>The mouse is over this object: with "Show NPC and creature names" off its name shows meanwhile.</summary>
    public bool Hovered
    {
        get => _hovered;
        set { if (_hovered == value) return; _hovered = value; ApplyNameSettings(); }
    }

    /// <summary>This object is the player's target: with "Show NPC and creature names" off its name still shows.</summary>
    public bool Targeted
    {
        get => _targeted;
        set { if (_targeted == value) return; _targeted = value; ApplyNameSettings(); }
    }

    /// <summary>
    /// Whether this object's name plate shows: off with "Show names"; players and ourselves
    /// always, anything else only with "Show NPC and creature names" or while it is the target
    /// or under the mouse.
    /// </summary>
    private void ApplyNameSettings()
    {
        if (_nameplate is null) return;
        var s = GameSettings.Current;
        _nameplate.Visible = !_nameHidden && s.ShowNames && (_isSelf || Object.IsPlayer || s.ShowNpcNames || _targeted || _hovered);
    }

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.ShowNames) or nameof(GameSettings.ShowNpcNames) or "*") ApplyNameSettings();
    }
    private MeshInstance3D?[] _parts = [];
    private AnimationSequencer? _sequencer;
    private bool _hasMotion;
    internal bool Dying { get; private set; }
    /// <summary>The motion it is showing (0 for none), for checks.</summary>
    public uint PlayingMotion => _sequencer?.Motion ?? 0;

    private bool StartDeath(uint stance)
    {
        if (_isSelf || Object.IsPlayer || !Object.IsCreature || _sequencer is null
            || !_sequencer.PlayDeath(stance)) return false;
        Dying = true;
        _mover.FaceTarget(null);
        _faceHeading = null;
        _mover.Carry(default, 0);
        _pending = 0;
        _frameSkip = 0;
        SetProcess(true);
        return true;
    }
    private StaticBody3D? _collision;
    private CollisionShape3D?[] _shapes = [];
    private double _pending;
    private int _frameSkip;

    // Remote objects move by their animation's root motion between position updates.
    private readonly bool _isSelf;
    private readonly RemoteBody _mover = new();    // where it goes between the server's updates
    private MotionState _motion = MotionState.Idle;
    private bool _standing;                        // it reached what it ran at, and is shown standing
    private double _sinceSync;
    private float? _faceHeading;                   // AC heading a server TurnTo is turning us toward
    private const float FaceTurnRate = 4f;         // rad/s
    private ushort? _lastActionStamp;              // the newest server action played (15-bit stamp)

    // Sound hooks (footsteps, swings) as animation frames pass.
    private readonly SoundHookTracker? _sounds = AudioManager.Instance?.CreateTracker();
    private readonly uint _soundTable;

    // Particle hooks (spell-casting sparks) as animation frames pass.
    private readonly EffectResources? _effectResources;
    private readonly AcClient.Core.Dat.Effects.EffectHookTracker? _effectHooks;

    /// <summary>Particle effects on this object (portal swirls, fires, spell visuals), once any have played.</summary>
    public EffectPlayer? Effects { get; private set; }

    public ObjectMarker(WorldObject obj, bool isSelf, ModelCache models, EffectResources? effects = null)
    {
        Object = obj;
        _isSelf = isSelf;
        _soundTable = AudioManager.Instance?.SoundTableFor(obj) ?? 0;
        _models = models;
        Name = $"{obj.Name} {obj.Guid:X8}";

        float scale = obj.Scale > 0 ? obj.Scale : 1f;
        _body.Scale = Vector3.One * scale;
        AddChild(_body);

        // A Setup (0x02…) or a bare GfxObj (0x01…) treated as a one-part Setup.
        if (obj.SetupId >> 24 == 0x02 && models.Library.GetSetup(obj.SetupId) is { } setup)
        {
            _setup = setup;
            _setupParts = setup.Parts;
            // The layout the server chose (a sign on its post, a banner hung; the default if the model lacks it), else resting.
            var frames = obj.PlacementId is not { } placement ? setup.RestingFrames
                : setup.Placements.TryGetValue((int)placement, out var chosen) && chosen.Count > 0 ? chosen : setup.DefaultFrames;
            _rest = Enumerable.Range(0, setup.Parts.Count)
                .Select(i => i < frames.Count ? frames[i] : PartFrame.Identity).ToArray();
        }
        else if (obj.SetupId >> 24 == 0x01)
        {
            _setupParts = [obj.SetupId];
            _rest = [PartFrame.Identity];
        }

        var (shape, colour, showName) = Placeholder(obj, isSelf);
        float top;
        if (BuildParts(obj.Appearance))
        {
            if (IsLifeStone(obj) && obj.IsInWorld) { _alwaysSolid = true; BuildBodyCylinder(); }
            else if (WantsCollision(obj)) BuildCollision();
            else if (!isSelf && (obj.IsCreature || obj.IsPlayer) && obj.IsInWorld) BuildBodyCylinder();
            if ((obj.IsCreature || obj.IsPlayer || isSelf) && obj.IsInWorld && !_alwaysSolid) MeasureBody();
            StartAnimation();
            CloseWaist();
            ApplyPose(_sequencer?.Pose ?? _rest);
            // The setup records the model's real height; posed-part bounds can be thrown far off
            // by a single part (a cloak or held item), which floated names high above people.
            float height = _setup is { Height: > 0.2f and < 60f } ? _setup.Height : Math.Min(BodyTop(), 3f);
            top = Math.Max(height * scale, 0.5f);
        }
        else if (_setupParts.Count > 0 && !isSelf && !obj.IsPlayer && !obj.IsCreature)
        {
            // A model with nothing solid in it (a ring spell's bolts, an effect's carrier): only its
            // particles show, as in retail, not a stand-in box.
            top = 0.5f;
        }
        else
        {
            _body.AddChild(new MeshInstance3D { Mesh = shape, MaterialOverride = MaterialFor(colour), Position = new Vector3(0, HeightOf(shape), 0) });
            top = HeightOf(shape) * 2;
        }
        PickHeight = top;
        SetProcess(_sequencer is { IsPlaying: true } || obj.FlightVelocity != default);
        Spin(obj.Omega);
        if (obj.Translucency > 0) ShowAllFades();

        if (showName)
        {
            AddChild(_nameplate = new Label3D
            {
                Text = obj.Name,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FixedSize = true,
                PixelSize = 0.0009f,
                FontSize = 22,
                OutlineSize = 6,
                Modulate = isSelf ? Ui.Palette.Gold : obj.IsPlayer ? new Color(0.6f, 0.8f, 1f) : obj.IsCreature ? new Color(1f, 0.85f, 0.75f) : new Color(0.85f, 0.75f, 1f),
                Position = new Vector3(0, top + 0.4f, 0),
                // Walls hide a name like its body: drawn through them, monsters in the next tunnel
                // showed as names floating in the rock. Our own stays on top.
                NoDepthTest = isSelf,
            });
            ApplyNameSettings();
            GameSettings.Changed += OnSettingChanged;
            TreeExiting += () => GameSettings.Changed -= OnSettingChanged;
        }

        // Persistent effects: a portal's swirl, a lifestone's glow, a fire's flames.
        if (effects is not null)
        {
            Effects = EffectPlayer.AttachDefault(this, obj, models, effects, PartTransform);
            if (Effects is not null) { Effects.Sound = PlayScriptSound; Effects.ObjectHook = OnObjectHook; }
            // A portal also gets a turning vortex behind its swirl (see PortalVortex).
            if ((obj.Type & ItemType.Portal) != 0 && _setup is not null && GameSettings.Current.Lighting != LightingSetting.Classic)
                Virindi.Effects.PortalVortex.Attach(this, _setup, effects, PartTransform);
            // A lifestone's crystal pulses, lights the ground and gives off motes (see LifestoneGlow).
            if (IsLifeStone(obj) && GameSettings.Current.Lighting != LightingSetting.Classic)
                LifestoneGlow.Attach(_body, _parts);
            _effectResources = effects;
            _effectHooks = new AcClient.Core.Dat.Effects.EffectHookTracker(effects.Library.GetAnimationHooks);
            // Even a pose that doesn't move has hooks (parts to hide): one step fires them, then it rests.
            if (_sequencer is not null) SetProcess(true);
        }
    }

    public WorldObject Object { get; }

    // Items drawn in this object's hands (a bow, a sword, a shield), by item guid.
    private readonly Dictionary<uint, (ObjectMarker Item, HoldingLocation At)> _held = new();

    /// <summary>
    /// Draws <paramref name="item"/> in this object's hand at its parent location (the Setup's
    /// holding location: a part and a frame on it), following the animation from then on.
    /// False if this model has no such location; the caller then frees the item.
    /// </summary>
    public bool Hold(ObjectMarker item, uint location)
    {
        if (_setup is null || !_setup.HoldingLocations.TryGetValue((int)location, out var at)) return false;
        Drop(item.Object.Guid);
        item.HideName();
        _held[item.Object.Guid] = (item, at);
        AddChild(item);
        PlaceHeld();
        if (_fades.Count > 0 || Object.Translucency > 0) ShowAllFades();
        return true;
    }

    /// <summary>Stops drawing an item held by this object (frees it).</summary>
    public void Drop(uint guid)
    {
        if (_held.Remove(guid, out var held)) held.Item.QueueFree();
    }

    /// <summary>Guids of the items this object is drawn holding.</summary>
    public IEnumerable<uint> HeldItems => _held.Keys;

    /// <summary>Hides the name over the object (a held item shows none).</summary>
    public void HideName()
    {
        if (_nameplate is not null) _nameplate.Visible = false;
        _nameHidden = true;
    }
    private bool _nameHidden;

    private void PlaceHeld()
    {
        foreach (var (item, at) in _held.Values)
        {
            var frame = new Transform3D(new Basis(ToGodot(at.Frame.Orientation)), ModelCache.ToGodot(at.Frame.Origin));
            item.Transform = PartTransform(at.Part) * frame;
        }
    }

    /// <summary>Height of the object, used for its name and when picking with the mouse.</summary>
    public float PickHeight { get; }

    /// <summary>
    /// The screen rectangle the object's drawn parts cover (each part's box projected through
    /// <paramref name="camera"/>), so a click anywhere on a door or gate finds it. False when the
    /// object has no drawn parts yet or is wholly behind the camera.
    /// </summary>
    public bool TryScreenRect(Camera3D camera, out Rect2 rect)
    {
        rect = default;
        bool any = false;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var part in _parts)
        {
            if (part is not { Mesh: { } mesh } || !part.IsVisibleInTree()) continue;
            var box = mesh.GetAabb();
            var xf = part.GlobalTransform;
            for (int c = 0; c < 8; c++)
            {
                var world = xf * box.GetEndpoint(c);
                if (camera.IsPositionBehind(world)) return false; // straddles the camera: let the centre test decide
                var p = camera.UnprojectPosition(world);
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
                any = true;
            }
        }
        if (!any) return false;
        rect = new Rect2(minX, minY, maxX - minX, maxY - minY);
        return true;
    }

    /// <summary>
    /// Plays what the object is now doing (from the server's motion updates). The first motion
    /// is the state the object was created in and shows at once (a door already open does not
    /// swing open as it appears); later ones play their transition, e.g. a door swinging, and
    /// held poses stay put. Ignored for objects without a motion table.
    /// </summary>
    public void SetMotion(MotionState state)
    {
        _mover.Carry(default, 0);
        if (_sequencer is null) return;
        // An already dead object entering view starts in its final pose.
        if (Dying || (_hasMotion && state.ForwardCommand == AnimationSequencer.Dead && StartDeath(state.Stance))) return;
        // A turn it made before it came into view is over.
        if (state.TurnsTo && !_hasMotion) state = MotionState.Idle with { Stance = state.Stance };
        _sequencer.SetMotion(state, immediate: !_hasMotion);
        _hasMotion = true;
        _motion = state;
        _standing = false;
        if (!_isSelf)
        {
            // The animation's own steps, longer the larger the body.
            var (v, w) = _sequencer.StateMotion(state);
            _mover.Carry(new System.Numerics.Vector2(v.X, v.Y) * _body.Scale.X, -w.Z);
        }
        if (_sequencer.IsStill) ApplyPose(_sequencer.Pose);
        SetProcess(_sequencer.IsPlaying || _spin != default || _effectHooks is not null || _mover.Busy); // a still pose rests after one step
    }

    /// <summary>Plays the state's one-shot actions (a spell gesture, an attack swing) over its current motion.</summary>
    public void PlayActions(MotionState state)
    {
        if (Dying || _sequencer is null || _sequencer.Motion == AnimationSequencer.Dead) return;
        bool played = false;
        // The server often sends a gesture as the main command (ACE's cast gesture does): for our
        // own character, whose state comes from local input, play it as a one-shot.
        if (_isSelf && IsOwnGesture(state.ForwardCommand))
            played = _sequencer.PlayOnce(StyleFor(state), state.ForwardCommand, state.ForwardSpeed);
        foreach (var action in state.Actions)
        {
            // The server repeats recent actions in later updates; each plays once, by its stamp.
            ushort stamp = (ushort)(action.Sequence & 0x7FFF);
            if (_lastActionStamp is { } last && (short)((stamp - last) << 1) <= 0) continue;
            _lastActionStamp = stamp;
            if (action.Command == AnimationSequencer.Dead && StartDeath(state.Stance)) return;
            _sequencer.Play(StyleFor(state), action.Command, action.Speed);
            played = true;
        }
        if (played)
        {
            if (state.Stance != MotionCommands.NonCombat) _mover.ContinueFacing();
            SetProcess(true);
        }
    }

    /// <summary>
    /// Lights the model gives off, for a lit object (a brazier, a portal, a bolt of fire).
    /// <paramref name="town"/>: under the sky (false) or in a room with a view of it (true), where it
    /// fades by day; null where it always shows.
    /// </summary>
    public void AddLights(bool? town = null)
    {
        foreach (var light in _setup?.Lights ?? []) _body.AddChild(town is { } indoors ? DungeonLight.MakeTown(light, indoors) : DungeonLight.Make(light));
    }

    /// <summary>Makes no sound (the figures on the gesture wheel).</summary>
    public bool Silent { get; init; }

    /// <summary>Acts a gesture out once from standing, with no server involved; its length in seconds, 0 if this model hasn't got it.</summary>
    public double ActGesture(uint motion)
    {
        if (_sequencer is null) return 0;
        _pending = 0;
        _sequencer.SetMotion(MotionState.Idle, immediate: true);
        if (AcClient.Core.World.Social.GameCommands.HeldPoses.TryGetValue(motion, out uint pose) && pose == motion)
        {
            // Only a pose (*sit*): shown as it is held.
            _sequencer.SetMotion(MotionState.Idle with { ForwardCommand = pose }, immediate: true);
            SetProcess(true);
            return 3;
        }
        if (!_sequencer.PlayOnce(_sequencer.Style, motion)) return 0;
        SetProcess(true);
        return _sequencer.OnceSeconds;
    }

    /// <summary>Stands still part-way through a gesture (<paramref name="part"/> 0 to 1), as a picture of it.</summary>
    public void HoldGesture(uint motion, double part)
    {
        double seconds = ActGesture(motion);
        SetProcess(false);
        if (_sequencer is null) return;
        _sequencer.Advance(seconds * part);
        ApplyPose(_sequencer.Pose);
    }

    /// <summary>
    /// A server command for our own character that is a gesture to play once, not movement we
    /// already animate locally: anything but Ready, walking, running, backing up, the held
    /// postures (sitting, crouching, sleeping) and dying or falling.
    /// </summary>
    private static bool IsOwnGesture(uint command)
    {
        const uint Dead = 0x40000011, Falling = 0x40000015;
        if (command is 0 or AnimationSequencer.Ready or AnimationSequencer.WalkForward or AnimationSequencer.WalkBackwards
            or AnimationSequencer.RunForward or Dead or Falling) return false;
        uint cls = command >> 24;
        return cls is 0x10 or 0x12 or 0x13 or 0x40; // actions, emotes, and the gesture substates
    }

    /// <summary>The style an action plays in: the current one, unless the server's state names another it already uses.</summary>
    private uint StyleFor(MotionState state) => _sequencer is { } s && s.Style != 0 ? s.Style : state.Stance;

    /// <summary>True if the object has a collision body (doors, chests, fixed things) and it is solid right now.</summary>
    public bool IsSolid => _collision is not null && !Object.IsProjectile && (_alwaysSolid || !Object.IsEthereal);

    /// <summary>
    /// Applies a physics-state change (SetState): an ethereal object (an open door) lets you
    /// through, so its collision is switched off; it comes back when the door closes.
    /// </summary>
    public void SetPhysicsState(AcClient.Core.World.Interaction.PhysicsState state)
    {
        Object.PhysicsState = state;
        UpdateCollisionEnabled();
    }

    /// <summary>Re-dresses the object (ObjDescEvent): swaps parts, textures and colours; keeps the animation going.</summary>
    public void SetAppearance(ObjDesc appearance)
    {
        Object.Appearance = appearance;
        if (_parts.Length == 0) return;
        BuildParts(appearance);
        CloseWaist();
        if (_collision is not null && !_cylinderBody) BuildCollision(); // a body cylinder doesn't depend on the parts
        ApplyPose(_sequencer?.Pose ?? _rest);
    }

    /// <summary>
    /// Takes the position and heading the server last gave. Creatures and other players glide
    /// there (<see cref="RemoteBody"/>); everything else, and all of it with <paramref name="jump"/>
    /// (the world was re-centred), is put there.
    /// </summary>
    public void Sync(bool jump = false)
    {
        if (Object.Position is not { } p) return;
        // Position updates can start a thrown item moving after it was created.
        if (_collision is not null && !_hasBody) UpdateCollisionEnabled();
        var at = AcSpace.ToGodot(p);
        _serverAt = at;
        _floorY = at.Y;
        if (!jump && _hasBody && !_isSelf && _mover.Correct(Flat(at), _faceHeading is null ? p.Heading : -Rotation.Y))
        {
            _lift = Position.Y - at.Y; // measured from the floor next (FollowFloor)
            Rotation = new Vector3(0, -_mover.Heading, 0);
            if (_mover.Busy || Math.Abs(_lift) > 0.001f) SetProcess(true);
        }
        else
        {
            Position = at;
            _lift = 0;
            if (_faceHeading is null) Rotation = new Vector3(0, -p.Heading, 0);
            _mover.Place(Flat(at), -Rotation.Y);
        }
        if (_spin != default) _body.Quaternion = Quaternion.Identity; // the server's heading has the spin so far
        _sinceSync = 0;
        _floorGap = null;
        _measureGap = true;
        if (Object.FlightVelocity != default) SetProcess(true);
        _fall?.Placed();
    }

    private ItemFall? _fall;

    /// <summary>Lets a loose item fall and land on what is under it, once its landblock is solid.</summary>
    public void LetFall(Func<int, int, bool> solid)
    {
        if (_fall is null && AcClient.Core.World.Movement.ItemDrop.Falls(Object)) AddChild(_fall = new ItemFall(this, solid));
    }

    /// <summary>The box round the drawn parts in the marker's own space (body scale included); null when nothing is drawn.</summary>
    public Aabb? LocalBounds()
    {
        Aabb? box = null;
        foreach (var p in _parts)
        {
            if (p is not { Mesh: { } mesh, Visible: true }) continue;
            var b = _body.Transform * p.Transform * mesh.GetAabb();
            box = box is { } so ? so.Merge(b) : b;
        }
        return box;
    }

    /// <summary>The box round one part as posed, relative to the marker; null when it isn't drawn.</summary>
    public Aabb? PartBounds(int i) =>
        i >= 0 && i < _parts.Length && _parts[i] is { Mesh: { } mesh } p ? _body.Transform * p.Transform * mesh.GetAabb() : null;

    /// <summary>For @objinfo: what was drawn (parts with a mesh, shown or hidden, or a placeholder) and where its top is.</summary>
    public string Describe()
    {
        int meshes = _parts.Count(p => p?.Mesh is not null), shown = _parts.Count(p => p is { Mesh: not null } && p.IsVisibleInTree());
        var box = new Aabb();
        bool any = false;
        foreach (var p in _parts)
        {
            if (p?.Mesh is not { } m) continue;
            var b = _body.Transform * p.Transform * m.GetAabb();
            box = any ? box.Merge(b) : b;
            any = true;
        }
        string size = any ? $", bounds {box.Size.X:0.#} x {box.Size.Y:0.#} x {box.Size.Z:0.#} m from {box.Position.Y:0.#} m up" : "";
        return _parts.Length == 0 ? "drawn as a placeholder (no model)" : $"{_parts.Length} parts, {meshes} with a mesh, {shown} shown{size}";
    }

    /// <summary>Part i's current transform relative to the marker (body scale included); the body's when absent.</summary>
    public Transform3D PartTransform(int i) =>
        i >= 0 && i < _parts.Length && _parts[i] is { } p ? _body.Transform * p.Transform : _body.Transform;

    /// <summary>
    /// A projectile hit: its model goes and its flight effects stop emitting (what is already in the
    /// air fades out on its own), so only the explosion played next is left, not a burning bolt
    /// hanging at the target until the server deletes it.
    /// </summary>
    public void Spend()
    {
        _body.Visible = false;
        Effects?.StopAll();
    }

    private static readonly Random SoundChance = new();

    /// <summary>A sound from one of the object's effect scripts (a spell's casting sound): flat for the player, else from the object.</summary>
    private void PlayScriptSound(AcClient.Core.Dat.Effects.EffectHook hook)
    {
        if (AudioManager.Instance is not { } audio) return;
        bool flat = Object.Guid == audio.PlayerGuid;
        switch (hook)
        {
            case AcClient.Core.Dat.Effects.SoundTableHook t when _soundTable != 0:
                var type = (AcClient.Core.Dat.Sound.SoundType)t.SoundType;
                if (flat) audio.PlaySound2D(_soundTable, type); else audio.PlaySound(this, _soundTable, type);
                break;
            case AcClient.Core.Dat.Effects.SoundHook w when SoundChance.NextDouble() < w.Probability:
                audio.PlayWave(w.SoundId, w.Volume, flat ? null : this);
                break;
        }
    }

    private Tween? _scaleTween;

    /// <summary>
    /// An effect hook that changes the object: Scale sets its scale to End over Time seconds (the
    /// Launch scripts size spell projectiles so: a bolt at 2, a streak at 0.5); Transparent fades
    /// the whole object or one part from Start to End (0 solid, 1 gone); SetOmega spins it.
    /// Luminous and Diffuse fades, which the game's data never uses, aren't drawn.
    /// </summary>
    private void OnObjectHook(AcClient.Core.Dat.Effects.EffectHook hook)
    {
        switch (hook)
        {
            case AcClient.Core.Dat.Effects.ScaleHook scale:
            {
                var target = Vector3.One * Math.Max(scale.End, 0.001f);
                _scaleTween?.Kill();
                if (scale.Time <= 0) _body.Scale = target;
                else (_scaleTween = CreateTween()).TweenProperty(_body, "scale", target, scale.Time);
                break;
            }
            case AcClient.Core.Dat.Effects.SpinHook spin:
                Spin(spin.Omega);
                break;
            case AcClient.Core.Dat.Effects.FadeHook { Type: AcClient.Core.Dat.Effects.HookType.Transparent } fade:
                for (int i = 0; i < _parts.Length; i++) FadePart(i, fade);
                break;
            case AcClient.Core.Dat.Effects.FadeHook { Type: AcClient.Core.Dat.Effects.HookType.TransparentPart } fade:
                FadePart(fade.Part, fade);
                break;
        }
    }

    // ------------------------------------------------------------------ see-through

    /// <summary>Each part's fade (0 solid, 1 gone) and the tween moving it. As in retail, a part stays as its last fade left it.</summary>
    private readonly Dictionary<int, (float Fade, Tween? Tween)> _fades = new();
    private Tween? _restore;
    private bool _gestureFaded;
    private float _cameraFade;

    /// <summary>How far the camera, close to our head, fades the whole model (0 not at all).</summary>
    public float CameraFade
    {
        get => _cameraFade;
        set
        {
            _cameraFade = value;
            ShowAllFades(); // every frame while fading: parts and held things may be new
        }
    }

    private void FadePart(int part, AcClient.Core.Dat.Effects.FadeHook fade)
    {
        if (part < 0 || part >= _parts.Length) return;
        if (_fades.TryGetValue(part, out var running)) running.Tween?.Kill();
        float start = Math.Clamp(fade.Start, 0f, 1f), end = Math.Clamp(fade.End, 0f, 1f);
        Tween? tween = null;
        if (fade.Time > 0 && start != end)
        {
            tween = CreateTween();
            tween.TweenMethod(Callable.From((float f) =>
            {
                _fades[part] = (f, tween);
                ShowFade(part);
            }), start, end, fade.Time);
        }
        _fades[part] = (tween is null ? end : start, tween);
        ShowFade(part);
    }

    /// <summary>Makes every part solid again (as solid as the server has it).</summary>
    public void ClearFades()
    {
        _restore?.Kill();
        _restore = null;
        _gestureFaded = false;
        foreach (var (_, tween) in _fades.Values) tween?.Kill();
        _fades.Clear();
        ShowAllFades();
    }

    /// <summary>
    /// A recall gesture leaves a player faded out, for the teleport that follows. If none comes
    /// (it was interrupted), the player comes back a moment after the next animation starts.
    /// </summary>
    private void WatchGestureFade(IReadOnlyList<AcClient.Core.Dat.Effects.EffectHook> fired, uint animation)
    {
        if (!Object.IsPlayer || (fired.Count == 0 && !_gestureFaded)) return;
        if (fired.OfType<AcClient.Core.Dat.Effects.FadeHook>().Any())
        {
            _gestureFaded = true;
            _restore?.Kill();
            _restore = null;
        }
        if (!_gestureFaded || _restore is not null || _effectResources is null) return;
        if (_effectResources.Library.GetAnimationHooks(animation).Any(h => h.Hook is AcClient.Core.Dat.Effects.FadeHook)) return;
        _restore = CreateTween();
        _restore.TweenInterval(1.5);
        _restore.TweenCallback(Callable.From(ClearFades));
    }

    /// <summary>A part's transparency: the server's or its fade, whichever hides more, with the camera's on top.</summary>
    private float TransparencyOf(int part)
    {
        float own = Math.Max(Math.Clamp(Object.Translucency, 0f, 1f), _fades.TryGetValue(part, out var f) ? f.Fade : 0f);
        return 1f - (1f - own) * (1f - _cameraFade);
    }

    private void ShowFade(int part)
    {
        float t = TransparencyOf(part);
        if (part < _parts.Length && _parts[part] is { } mesh && IsInstanceValid(mesh)) SetTransparency(mesh, t);
        if (part == 0 && _waist is not null && IsInstanceValid(_waist)) SetTransparency(_waist, t);
        // What a hand holds goes with the hand.
        foreach (var (item, at) in _held.Values)
            if (at.Part == part && IsInstanceValid(item)) item.CameraFade = t;
    }

    private void ShowAllFades()
    {
        for (int i = 0; i < _parts.Length; i++) ShowFade(i);
    }

    private static void SetTransparency(GeometryInstance3D mesh, float t)
    {
        mesh.Transparency = t;
        mesh.CastShadow = t > 0.5f ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
    }

    // ------------------------------------------------------------------ spin

    private Vector3 _spin; // world axis times radians a second

    /// <summary>
    /// Spins the model about a world axis (AC axes, radians a second; zero stops it). Not people
    /// and creatures: their turning comes with their movement.
    /// </summary>
    public void Spin(System.Numerics.Vector3 omega)
    {
        if (Object.IsPlayer || Object.IsCreature) return;
        _spin = ModelCache.ToGodot(omega);
        if (_spin != default) SetProcess(true);
    }

    private void StepSpin(double delta)
    {
        float rate = _spin.Length();
        if (rate < 1e-6f) return;
        var axis = (Quaternion.Inverse() * _spin / rate).Normalized(); // the marker may be turned; the axis is the world's
        _body.Quaternion = (new Quaternion(axis, rate * (float)delta) * _body.Quaternion).Normalized();
    }

    /// <summary>The effect player, created on first use.</summary>
    public EffectPlayer EnsureEffects(EffectResources resources)
    {
        if (Effects is null)
        {
            Effects = new EffectPlayer(resources, PartTransform) { Sound = PlayScriptSound, ObjectHook = OnObjectHook };
            AddChild(Effects);
        }
        return Effects;
    }

    /// <summary>Moves the marker to a given position (the player's own, predicted locally).</summary>
    public void SyncTo(AcClient.Core.World.Position p)
    {
        Position = AcSpace.ToGodot(p);
        Rotation = new Vector3(0, -p.Heading, 0);
        _floorY = Position.Y;
        _mover.Place(Flat(Position), p.Heading);
    }

    /// <summary>
    /// Turns to face <paramref name="heading"/> (AC radians, clockwise from north), as the server
    /// orders with TurnTo: an NPC turning toward the player who uses it. Replaces the free spin
    /// the TurnRight animation would otherwise imply.
    /// </summary>
    public void FaceHeading(float heading)
    {
        _mover.FaceTarget(null);
        _faceHeading = heading;
        _mover.Carry(default, 0);
        SetProcess(true);
    }

    public void FaceTarget(Func<ObjectMarker?> target)
    {
        if (!_hasBody || _isSelf || !Object.IsCreature || Object.IsPlayer) return;
        _faceHeading = null;
        _mover.FaceTarget(() => target()?.AsGoal(false));
        SetProcess(true);
    }

    /// <summary>
    /// It faces what the server told it to face, so it stands. The server sends nothing at the end
    /// of a TurnTo, and an NPC that turned to its customer went on stepping in place.
    /// </summary>
    private void EndTurn()
    {
        _motion = MotionState.Idle with { Stance = _motion.Stance };
        _mover.Carry(default, 0);
        if (!Dying) _sequencer?.SetMotion(_motion);
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("creatures and objects");
        StepSpin(delta);
        if (_faceHeading is { } wanted)
        {
            float current = -Rotation.Y;
            float error = Mathf.Wrap(wanted - current, -Mathf.Pi, Mathf.Pi);
            float step = FaceTurnRate * (float)delta;
            if (Mathf.Abs(error) <= step)
            {
                Rotation = new Vector3(0, -wanted, 0);
                _faceHeading = null;
            }
            else Rotation = new Vector3(0, -(current + Mathf.Sign(error) * step), 0);
        }
        // Free flight: a projectile (a fireball, an arrow) moves at the velocity the server gave it.
        if (!_isSelf && Object.FlightVelocity != default && _sinceSync < 10.0)
        {
            _sinceSync += delta;
            var v = Object.FlightVelocity;
            Position += new Vector3(v.X, v.Z, -v.Y) * (float)delta;
        }
        else if (_hasBody && !_isSelf && !Dying) Travel((float)delta);
        if (_sequencer is null) return;
        if (_motion.TurnsTo && _faceHeading is null && !_mover.Turning) EndTurn();

        // Distant objects animate less often: the motion is too small to see and it saves the CPU.
        _pending += delta;
        if (_frameSkip-- > 0) return;
        float distance = GetViewport().GetCamera3D() is { } camera ? camera.GlobalPosition.DistanceTo(GlobalPosition) : 0;
        _frameSkip = distance < 40 ? 0 : distance < 90 ? 2 : 6;

        _sequencer.Advance(_pending);
        _pending = 0;
        if (!Silent && _sounds is not null && _soundTable != 0 && AudioManager.Instance is { } audio)
        {
            var hooks = _sounds.Update(_sequencer.CurrentAnimation, _sequencer.CurrentFrame, _sequencer.PlayingForward);
            if (hooks.Count > 0) audio.OnAnimationHooks(this, _soundTable, hooks, flat: Object.Guid == audio.PlayerGuid);
        }
        if (_effectHooks is not null && _effectResources is not null)
        {
            var s = _sequencer;
            var fired = _effectHooks.Update(s.SegmentSerial, s.CurrentAnimation, s.CurrentFrame, s.PlayingForward, s.SegmentStartFrame, s.SegmentEndFrame);
            if (fired.Count > 0)
            {
                var player = EnsureEffects(_effectResources);
                foreach (var hook in fired) player.FireAnimationHook(hook);
            }
            WatchGestureFade(fired, s.CurrentAnimation);
        }
        ApplyPose(_sequencer.Pose);
        if (_sequencer.IsStill && Object.FlightVelocity == default && _spin == default && !_mover.Busy && _lift == 0) SetProcess(false); // a held pose (a door at rest): nothing more to do
    }

    // ------------------------------------------------------------------ floor

    /// <summary>How far above the floor the server last put this creature (0 walking, more flying); null when no floor was found.</summary>
    private float? _floorGap;
    private bool _measureGap;
    /// <summary>A floor further than this from where the creature would be is another storey, not this slope.</summary>
    private const float FloorReach = 1.5f;

    /// <summary>The height it is on its way to, and how far above that it is still drawn.</summary>
    private float _floorY, _lift;
    private Vector3 _serverAt;

    /// <summary>
    /// Between server updates, keeps a creature running over a slope, ramp or stairs at its
    /// height above the floor, instead of at the height of its last update (where it sank into a
    /// rising floor, or hung over a falling one). Flying creatures keep their gap above it.
    /// </summary>
    private void FollowFloor(float dt)
    {
        if (Object.IsCreature)
        {
            if (_measureGap)
            {
                _measureGap = false;
                _floorGap = FloorBelow(_serverAt) is { } under ? _serverAt.Y - under : null;
                // Still on its way there, it stands on the floor where it is, up or down the slope from that.
                float away = new Vector2(Position.X - _serverAt.X, Position.Z - _serverAt.Z).Length();
                if (_floorGap is { } above && FloorBelow(Position) is { } own && Math.Abs(own + above - _serverAt.Y) <= 0.5f + 1.5f * away)
                {
                    _floorY = own + above;
                    _lift = Position.Y - _floorY;
                }
            }
            if (_floorGap is { } gap && FloorBelow(new Vector3(Position.X, _floorY, Position.Z)) is { } floor
                && Math.Abs(floor + gap - _floorY) <= FloorReach) _floorY = floor + gap;
        }
        _lift *= MathF.Exp(-10 * dt);
        if (Math.Abs(_lift) < 0.005f) _lift = 0;
        Position = new Vector3(Position.X, _floorY + _lift, Position.Z);
    }

    // ------------------------------------------------------------------ bodies

    // Every creature and player in the world: what the moving ones go round.
    private static readonly List<ObjectMarker> Bodies = new();
    private static readonly List<BodyObstacle> Around = new();
    private bool _hasBody;

    public override void _ExitTree() => Bodies.Remove(this);

    private static System.Numerics.Vector2 Flat(Vector3 v) => new(v.X, -v.Z);

    /// <summary>
    /// The sizes its movement goes by. Distances are measured from the Setup's radius; what bodies stop
    /// each other at is its collision spheres or cylinders, which are narrower.
    /// </summary>
    private void MeasureBody()
    {
        _hasBody = true;
        Bodies.Add(this);
        float scale = _body.Scale.X;
        float radius = _setup is { Radius: > 0.05f and < 20f } ? _setup.Radius : 0.68f;
        _mover.Radius = radius * scale;
        _mover.SolidRadius = SolidRadius(radius) * scale;
        _mover.Height = (_setup is { Height: > 0.2f and < 60f } ? _setup.Height : 1.8f) * scale;
    }

    private float SolidRadius(float radius)
    {
        float solid = 0;
        if (_setup is not null)
        {
            foreach (var c in _setup.CylSpheres) solid = Math.Max(solid, c.Radius);
            if (solid == 0) foreach (var s in _setup.Spheres) solid = Math.Max(solid, s.Radius);
        }
        return solid > 0.05f ? Math.Min(solid, radius) : radius * 0.7f;
    }

    private RemoteBody.Goal? AsGoal(bool edges) => !IsInstanceValid(this) || !IsInsideTree() ? null
        : new RemoteBody.Goal(_mover.Position, edges ? _mover.Radius : 0);

    /// <summary>
    /// The server sent this one running at another (a monster at the player) or to a spot: it goes to
    /// where that is now and stops as far off as the server asked, measured from both bodies' edges.
    /// </summary>
    public void Chase(Func<ObjectMarker?> target, MotionTarget order)
    {
        bool edges = (order.Flags & MoveToFlags.UseSpheres) != 0;
        Pursue(() => target()?.AsGoal(edges), order);
        FaceTarget(target);
    }

    public void GoTo(AcClient.Core.World.Position spot, MotionTarget order) =>
        Pursue(() => new RemoteBody.Goal(Flat(AcSpace.ToGodot(spot)), 0), order);

    private void Pursue(Func<RemoteBody.Goal?> goal, MotionTarget order)
    {
        if (!_hasBody || _isSelf || goal() is not { } first) return;
        _faceHeading = null;
        bool edges = (order.Flags & MoveToFlags.UseSpheres) != 0;
        float own = edges ? _mover.Radius : 0;
        if (order.Walks(System.Numerics.Vector2.Distance(first.Centre, _mover.Position) - own - first.Radius))
            SetMotion(_motion with { ForwardCommand = MotionCommands.WalkForward, ForwardSpeed = order.Speed });
        // Measured between middles, its own radius doesn't count.
        _mover.Chase(goal, edges ? order.StopDistance : order.StopDistance - _mover.Radius, (order.Flags & MoveToFlags.Sticky) != 0 && order.TargetGuid != 0);
        SetProcess(true);
    }

    /// <summary>It strikes at <paramref name="target"/> and keeps at arm's length of it for a moment.</summary>
    public void StickTo(Func<ObjectMarker?> target)
    {
        if (!_hasBody || _isSelf) return;
        _faceHeading = null;
        _mover.StickTo(() => target()?.AsGoal(true));
        FaceTarget(target);
        SetProcess(true);
    }

    /// <summary>Metres between the solid parts of this body and <paramref name="other"/>'s; less than 0 when they overlap.</summary>
    public float SolidGap(ObjectMarker other) =>
        System.Numerics.Vector2.Distance(_mover.Position, other._mover.Position) - _mover.SolidRadius - other._mover.SolidRadius;

    private void Travel(float dt)
    {
        if (!_mover.Busy && _lift == 0 && !_measureGap) return;
        _mover.Heading = -Rotation.Y;
        Around.Clear();
        var here = _mover.Position;
        foreach (var other in Bodies)
        {
            if (other == this) continue;
            var apart = other._mover.Position - here;
            float reach = other._mover.SolidRadius + _mover.SolidRadius + 3f;
            if (Math.Abs(apart.X) > reach || Math.Abs(apart.Y) > reach || other.Object.IsEthereal) continue;
            Around.Add(new BodyObstacle(other._mover.Position, other._mover.SolidRadius, other._floorY, other._floorY + other._mover.Height));
        }
        _walls ??= step => Flat(AlongWalls(new Vector3(step.X, 0, -step.Y)));
        _mover.Step(dt, _floorY, Object.IsEthereal ? [] : Around, _walls);
        Position = new Vector3(_mover.Position.X, Position.Y, -_mover.Position.Y);
        Rotation = new Vector3(0, -_mover.Heading, 0);
        FollowFloor(dt);

        // A blocked creature waits in its stance while the chase keeps trying to advance.
        bool standing = _mover.Arrived || (_mover.StrideStopped && Object.IsCreature && !Object.IsPlayer
            && _motion.ForwardCommand is MotionCommands.RunForward or MotionCommands.WalkForward);
        if (standing == _standing || _sequencer is null) return;
        _standing = standing;
        _sequencer.SetMotion(_standing ? MotionState.Idle with { Stance = _motion.Stance } : _motion, immediate: false);
    }

    private Func<System.Numerics.Vector2, System.Numerics.Vector2>? _walls;

    /// <summary>
    /// The part of a creature's guessed step that the world's walls allow: it stops at one, sliding
    /// along it, until the server says which way round it went. Straight at the player it ran into
    /// walls and jumped back at every update. Checked at knee and chest height, its own width ahead.
    /// </summary>
    private Vector3 AlongWalls(Vector3 step)
    {
        if (!(Object.IsCreature || Object.IsPlayer) || step.LengthSquared() < 1e-10f || GetWorld3D()?.DirectSpaceState is not { } space) return step;
        float scale = _body.Scale.X;
        float width = Math.Clamp((_setup?.Radius ?? 0.5f) * scale, 0.25f, 1.2f), tall = Math.Clamp((_setup?.Height ?? 1.8f) * scale, 0.8f, 4f);
        for (int turn = 0; turn < 2; turn++)
        {
            float length = step.Length();
            var way = step / length;
            Vector3? wall = null;
            foreach (float height in (ReadOnlySpan<float>)[MathF.Max(0.65f, tall * 0.3f), tall * 0.7f]) // over what is stepped up
            {
                _wallRay ??= new PhysicsRayQueryParameters3D { CollisionMask = CollisionCache.WorldLayer };
                _wallRay.From = GlobalPosition + Vector3.Up * height;
                _wallRay.To = _wallRay.From + way * (width + length);
                var hit = space.IntersectRay(_wallRay);
                if (hit.Count == 0) continue;
                var normal = hit["normal"].AsVector3();
                if (Math.Abs(normal.Y) >= CollisionMover.FloorY) continue; // a ramp
                if (normal.Dot(way) > 0) normal = -normal; // seen from behind
                wall = new Vector3(normal.X, 0, normal.Z).Normalized();
                break;
            }
            if (wall is not { } n) return step;
            step -= n * step.Dot(n);
            if (step.LengthSquared() < 1e-10f) return Vector3.Zero;
        }
        return Vector3.Zero; // a corner
    }

    private PhysicsRayQueryParameters3D? _wallRay;

    /// <summary>The world's floor (cells, terrain, solid scenery) under <paramref name="at"/>, looking from a little above it.</summary>
    private float? FloorBelow(Vector3 at)
    {
        if (GetWorld3D()?.DirectSpaceState is not { } space) return null;
        var query = PhysicsRayQueryParameters3D.Create(at + Vector3.Up * 1.2f, at + Vector3.Down * 3f, CollisionCache.WorldLayer);
        var hit = space.IntersectRay(query);
        // Never lift the feet onto a steep face or the underside of a ledge.
        if (hit.Count == 0 || hit["normal"].AsVector3().Y < CollisionMover.FloorY) return null;
        float y = hit["position"].AsVector3().Y;
        return y <= at.Y + 0.6f ? y : null;
    }

    // ------------------------------------------------------------------ parts

    /// <summary>(Re)creates a MeshInstance3D per part with the appearance applied; false if nothing could be drawn.</summary>
    // Two at a time: the reading is worth a processor or two, not all of them.
    private static readonly System.Threading.Tasks.TaskFactory Readers = new(new System.Threading.Tasks.ConcurrentExclusiveSchedulerPair(System.Threading.Tasks.TaskScheduler.Default, 2).ConcurrentScheduler);

    /// <summary>
    /// Reads and decodes in the background what drawing <paramref name="obj"/> needs from the dats. The
    /// libraries keep it, so a marker made once the task is done has little left to do. Any thread.
    /// </summary>
    public static System.Threading.Tasks.Task Warm(WorldObject obj, ModelCache models, EffectResources? effects = null) => Readers.StartNew(() =>
    {
        try
        {
            var setup = obj.SetupId >> 24 == 0x02 ? models.Library.GetSetup(obj.SetupId) : null;
            IReadOnlyList<uint> parts = setup?.Parts ?? (obj.SetupId >> 24 == 0x01 ? [obj.SetupId] : []);
            var desc = obj.Appearance;
            var resolved = parts.Count == 0 || desc.IsEmpty ? null : ResolvedAppearance.Resolve(parts, desc);
            var drawn = resolved?.Parts ?? parts;
            for (int i = 0; i < drawn.Count; i++)
                if (models.Library.GetGfxObj(drawn[i]) is { } mesh)
                {
                    models.PreparePart(drawn[i], obj.IsLooseWear);
                    foreach (var sub in mesh.Submeshes) models.Read(sub.SurfaceId, i, resolved);
                }
            if (setup is not null) effects?.Read(setup.DefaultScript);
            uint motions = obj.MotionTableId != 0 ? obj.MotionTableId : setup?.DefaultMotionTable ?? 0;
            if (motions != 0) models.Animations.GetMotionTable(motions);
        }
        catch (Exception) { /* drawing it tries again and says what it can't read */ }
    });

    private bool BuildParts(ObjDesc desc)
    {
        if (_setupParts.Count == 0) return false;
        var resolved = desc.IsEmpty ? null : ResolvedAppearance.Resolve(_setupParts, desc);
        var gfxObjs = resolved?.Parts ?? _setupParts;

        var parts = new MeshInstance3D?[gfxObjs.Count];
        bool any = false;
        for (int i = 0; i < gfxObjs.Count; i++)
        {
            if (_models.GetPart(gfxObjs[i], Object.IsLooseWear) is not { } part)
            {
                if (i < _parts.Length) _parts[i]?.QueueFree();
                continue;
            }
            var instance = i < _parts.Length && _parts[i] is { } existing ? existing : new MeshInstance3D { Name = $"Part{i}", Layers = 1 | DungeonLight.FigureLayer };
            if (instance.GetParent() is null) _body.AddChild(instance);
            instance.Mesh = part.Mesh;
            for (int s = 0; s < part.SurfaceIds.Length; s++)
                instance.SetSurfaceOverrideMaterial(s, resolved is null ? null : _models.MaterialFor(part.SurfaceIds[s], i, resolved));
            parts[i] = instance;
            any = true;
        }
        _parts = parts;
        if (_fades.Count > 0 || _cameraFade > 0 || Object.Translucency > 0) ShowAllFades();
        return any;
    }

    private MeshInstance3D? _waist;

    /// <summary>
    /// Draws the character's own waist inside leggings that don't reach the chest above them (see
    /// <see cref="WaistGap"/>), a little slimmer so that it stays inside. It moves with the leggings.
    /// </summary>
    private void CloseWaist()
    {
        uint own = 0;
        ResolvedAppearance? look = null;
        if (_setup is not null && !Object.Appearance.IsEmpty && _parts.Length > 0 && _parts[0] is not null)
        {
            look = ResolvedAppearance.Resolve(_setupParts, Object.Appearance);
            own = WaistGap.Filler(_setup, look.Parts, _sequencer?.Pose ?? _rest, _models.Library.GetGfxObj);
        }
        if (own == 0 || _models.GetPart(own) is not { } part)
        {
            if (_waist is not null && IsInstanceValid(_waist)) _waist.QueueFree();
            _waist = null;
            return;
        }
        if (_waist is null || !IsInstanceValid(_waist) || _waist.GetParent() != _parts[0])
        {
            if (_waist is not null && IsInstanceValid(_waist)) _waist.QueueFree();
            _waist = new MeshInstance3D { Name = "Waist", Layers = 1 | DungeonLight.FigureLayer };
            _parts[0]!.AddChild(_waist);
        }
        _waist.Mesh = part.Mesh;
        for (int s = 0; s < part.SurfaceIds.Length; s++)
            _waist.SetSurfaceOverrideMaterial(s, _models.MaterialFor(part.SurfaceIds[s], 0, look));
        var centre = part.Mesh.GetAabb().GetCenter();
        var slim = new Vector3(0.92f, 1f, 0.92f);
        _waist.Transform = new Transform3D(Basis.FromScale(slim), centre - centre * slim);
        ShowFade(0);
    }

    private void StartAnimation()
    {
        uint tableId = Object.MotionTableId != 0 ? Object.MotionTableId : _setup?.DefaultMotionTable ?? 0;
        var table = _models.Animations.GetMotionTable(tableId);
        if (table is not null)
        {
            _sequencer = new AnimationSequencer(table, _models.Animations.GetAnimation, _rest);
            _sequencer.SetMotion(MotionState.Idle);
        }
        else if (_setup is { DefaultAnimation: not 0 } setup)
        {
            _sequencer = new AnimationSequencer(null, _models.Animations.GetAnimation, _rest);
            _sequencer.Loop(setup.DefaultAnimation);
        }
        _sequencer?.Advance(0);
    }

    private void ApplyPose(IReadOnlyList<PartFrame> pose)
    {
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_parts[i] is not { } part) continue;
            var frame = i < pose.Count ? pose[i] : PartFrame.Identity;
            var scale = _setup is not null && i < _setup.DefaultScale.Count ? _setup.DefaultScale[i] : System.Numerics.Vector3.One;
            part.Transform = new Transform3D(new Basis(ToGodot(frame.Orientation)) * Basis.FromScale(new Vector3(scale.X, scale.Z, scale.Y)), ModelCache.ToGodot(frame.Origin));
            // Collision follows the part without its scale (baked into the shape: physics wants unscaled shapes).
            if (i < _shapes.Length && _shapes[i] is { } shape)
                shape.Transform = new Transform3D(new Basis(ToGodot(frame.Orientation)), ModelCache.ToGodot(frame.Origin));
        }
        if (_held.Count > 0) PlaceHeld();
    }

    // ------------------------------------------------------------------ collision

    private static readonly Dictionary<(Mesh, Vector3), Shape3D?> ConvexShapes = new();

    /// <summary>
    /// Fixed things you bump into get a body: doors, chests and other containers, and anything
    /// the server marks static (signs, wells, lifestones). Creatures and players are left out for
    /// now, as are loose items, portals (always ethereal) and things that ignore collisions.
    /// </summary>
    // Lifestones: the server flags them ethereal / ignore-collisions, yet you can't walk into one.
    private bool _alwaysSolid, _cylinderBody;

    private static bool IsLifeStone(WorldObject obj) =>
        AcClient.Core.World.Interaction.Interactions.Classify(obj) == AcClient.Core.World.Interaction.InteractionKind.LifeStone;

    private static bool WantsCollision(WorldObject obj)
    {
        if (obj.IsProjectile || obj.IsCreature || obj.IsPlayer || !obj.IsInWorld) return false;
        if ((obj.PhysicsState & AcClient.Core.World.Interaction.PhysicsState.IgnoreCollisions) != 0) return false;
        var kind = AcClient.Core.World.Interaction.Interactions.Classify(obj);
        if (kind is AcClient.Core.World.Interaction.InteractionKind.Portal
            or AcClient.Core.World.Interaction.InteractionKind.Corpse) return false;
        return kind is AcClient.Core.World.Interaction.InteractionKind.Door or AcClient.Core.World.Interaction.InteractionKind.Container
            or AcClient.Core.World.Interaction.InteractionKind.LifeStone
            || (obj.PhysicsState & AcClient.Core.World.Interaction.PhysicsState.Static) != 0
            // Fixtures the server places (forges, anvils, signs, wells): they can't be picked up
            // ("stuck") and aren't ethereal, so they block like the retail client.
            || ((obj.DescriptionFlags & AcClient.Core.World.Interaction.ObjectDescriptionFlags.Stuck) != 0 && !obj.IsEthereal
                && (obj.DescriptionFlags & AcClient.Core.World.Interaction.ObjectDescriptionFlags.UiHidden) == 0);
    }

    /// <summary>
    /// (Re)builds the body: a convex hull per drawn part, posed like the part, on collision layer
    /// 1 (what the player collides with) and scanning nothing itself. Switched off while ethereal.
    /// </summary>
    private void BuildCollision()
    {
        if (_collision is null)
        {
            _collision = new StaticBody3D { Name = "Collision", CollisionLayer = CollisionCache.WorldLayer | CollisionCache.OutdoorLayer, CollisionMask = 0 };
            _body.AddChild(_collision);
        }
        foreach (var old in _shapes) old?.QueueFree();

        _shapes = new CollisionShape3D?[_parts.Length];
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_parts[i]?.Mesh is not { } mesh) continue;
            var s = _setup is not null && i < _setup.DefaultScale.Count ? _setup.DefaultScale[i] : System.Numerics.Vector3.One;
            if (ConvexShape(mesh, new Vector3(s.X, s.Z, s.Y)) is not { } shape) continue;
            _shapes[i] = new CollisionShape3D { Name = $"Part{i}", Shape = shape };
            _collision.AddChild(_shapes[i]);
        }
        UpdateCollisionEnabled();
    }

    /// <summary>
    /// People and creatures: an upright cylinder from the Setup's radius and height (a human is
    /// about 0.5 m by 1.8 m), so you bump into them as in the retail client (they block, never push). It moves with the
    /// marker; mounts and huge creatures use their own setup sizes.
    /// </summary>
    private void BuildBodyCylinder()
    {
        _cylinderBody = true;
        float radius = _setup is { Radius: > 0.05f and < 20f } ? _setup.Radius : 0.5f;
        if (_alwaysSolid) radius = Math.Max(radius, 0.7f); // a lifestone's base is wider than a person
        float height = _setup is { Height: > 0.2f and < 60f } ? _setup.Height : 1.8f;
        if (!_alwaysSolid) radius = SolidRadius(radius);
        // Setup sizes are already in the object's units; the body node carries the scale.
        // Creatures and players are moved by the server, so they go on the obstacle layer: they stop
        // the player but never push them (CollisionCache.ObstacleLayer). A lifestone never moves and
        // stays part of the world.
        _collision = CollisionCache.NewObstacleBody(Math.Min(radius, 0.45f * height), height, out var shape);
        if (_alwaysSolid) _collision.CollisionLayer = CollisionCache.WorldLayer | CollisionCache.OutdoorLayer;
        _body.AddChild(_collision);
        _shapes = [shape];
        UpdateCollisionEnabled();
    }

    private void UpdateCollisionEnabled()
    {
        if (_collision is null) return;
        bool solid = IsSolid;
        foreach (var shape in _shapes)
            shape?.SetDeferred(CollisionShape3D.PropertyName.Disabled, !solid);
    }

    /// <summary>The convex hull of a part's mesh with its scale baked in, shared between objects; null for a degenerate mesh.</summary>
    private static Shape3D? ConvexShape(Mesh mesh, Vector3 scale)
    {
        if (ConvexShapes.TryGetValue((mesh, scale), out var cached)) return cached;
        Shape3D? shape = null;
        var vertices = mesh.GetFaces();
        if (vertices.Length >= 3)
        {
            var points = vertices.Select(p => p * scale).Distinct().ToList();
            // A flat panel (a thin door leaf) still needs some thickness to stop you: thicken it
            // along its thinnest axis.
            var size = mesh.GetAabb().Size * scale;
            var thin = size.X <= size.Y && size.X <= size.Z ? Vector3.Right : size.Y <= size.Z ? Vector3.Up : Vector3.Back;
            if (size.Dot(thin) < 0.05f)
                points = points.SelectMany(p => new[] { p + thin * 0.05f, p - thin * 0.05f }).ToList();
            if (size.Length() > 0.05f) shape = new ConvexPolygonShape3D { Points = points.ToArray() };
        }
        ConvexShapes[(mesh, scale)] = shape;
        return shape;
    }

    /// <summary>AC rotation to Godot: the axis maps like a vector (x, z, -y); the angle is unchanged.</summary>
    private static Quaternion ToGodot(SysQuaternion q)
    {
        var g = new Quaternion(q.X, q.Z, -q.Y, q.W);
        return g.LengthSquared() > 1e-8f ? g.Normalized() : Quaternion.Identity;
    }

    /// <summary>The highest point of the posed parts, in the body's space.</summary>
    private float BodyTop()
    {
        float top = 0;
        foreach (var part in _parts)
            if (part?.Mesh is { } mesh)
                top = Math.Max(top, (part.Transform * mesh.GetAabb()).End.Y);
        return top;
    }

    // ------------------------------------------------------------------ placeholders

    private static (Mesh Mesh, Color Colour, bool ShowName) Placeholder(WorldObject obj, bool isSelf)
    {
        if (isSelf) return (new CapsuleMesh { Radius = 0.4f, Height = 1.8f }, new Color(1f, 0.8f, 0.3f), true);
        if (obj.IsPlayer) return (new CapsuleMesh { Radius = 0.4f, Height = 1.8f }, new Color(0.35f, 0.6f, 1f), true);
        if (obj.IsCreature) return (new CapsuleMesh { Radius = 0.45f, Height = 1.8f }, new Color(0.85f, 0.3f, 0.25f), true);
        if ((obj.Type & ItemType.Portal) != 0) return (new TorusMesh { InnerRadius = 0.9f, OuterRadius = 1.3f }, new Color(0.7f, 0.35f, 1f), true);
        if ((obj.Type & ItemType.LifeStone) != 0) return (new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.8f, Height = 2f }, new Color(0.3f, 0.9f, 1f), true);
        if ((obj.Type & ItemType.Container) != 0) return (new BoxMesh { Size = new Vector3(1f, 0.7f, 0.7f) }, new Color(0.55f, 0.38f, 0.2f), false);
        if ((obj.Type & (ItemType.Misc | ItemType.Useless)) != 0 && obj.Name.Contains("Door")) return (new BoxMesh { Size = new Vector3(1.2f, 2.2f, 0.2f) }, new Color(0.45f, 0.3f, 0.18f), false);
        return (new BoxMesh { Size = new Vector3(0.5f, 0.5f, 0.5f) }, new Color(0.75f, 0.72f, 0.6f), false);
    }

    private static float HeightOf(Mesh mesh) => mesh switch
    {
        CapsuleMesh c => c.Height / 2,
        CylinderMesh c => c.Height / 2,
        BoxMesh b => b.Size.Y / 2,
        TorusMesh t => t.OuterRadius,
        _ => 0.5f,
    };

    private static StandardMaterial3D MaterialFor(Color colour)
    {
        if (!Materials.TryGetValue(colour, out var material))
            Materials[colour] = material = new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.6f };
        return material;
    }
}
