using System.Collections.Concurrent;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Scenery;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World.Map;
using Godot;
using Virindi.World;
using SysVector2 = System.Numerics.Vector2;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Map;

/// <summary>How the map is looked at.</summary>
public enum AtlasView { Isometric, TopDown, Orbit }

/// <summary>
/// The map's own 3D world: all of Dereth's ground in one draw (CDLOD, see
/// <see cref="TerrainQuadtree"/> and atlas_terrain.gdshader), and near the ground the buildings,
/// fixed objects and trees of the landblocks in view, one MultiMesh per model. It draws a picture
/// only when something changed, so an open map that is not being moved costs nothing.
/// Global positions are AC's: metres, x east, y north, z up.
/// </summary>
public partial class AtlasWorld : SubViewport
{
    public const float MetresAcross = 2040 * 24f, Half = MetresAcross / 2;
    /// <summary>View heights (metres of ground up the screen): the closest, the farthest, and where models appear.</summary>
    public const float Closest = 14, Farthest = 62000, ModelsWithin = 3000;
    private const int Side = 2041, MostBlocks = 420;
    /// <summary>How close the view must be for the rooms inside buildings: farther off no doorway can be seen into.</summary>
    private const float RoomsWithin = 1200;
    private const uint RoomIds = 0xF0000000;
    private const double BudgetMs = 6;

    private readonly DatCollection _dats;
    private readonly ModelCache _models;
    private readonly CellBuilder? _cells;
    private readonly Texture2DArray? _ground;
    private static readonly Color Haze = Color.FromHtml("#93B2CF"), Sea = Color.FromHtml("#1A294B");
    private readonly Godot.Environment _air;
    private readonly Camera3D _camera = new() { Current = true };
    private readonly DirectionalLight3D _sun;
    private readonly Node3D _modelRoot = new() { Name = "Models" };
    private readonly MultiMesh _patches;
    private readonly ShaderMaterial _material;
    private readonly List<TerrainQuadtree.Patch> _selected = new();
    private float[] _buffer = [];
    private TerrainQuadtree? _tree;
    private float[]? _heights;
    private byte[]? _types;
    private Task<Loaded>? _loading;
    private int _draws = 3; // frames still to draw

    private sealed record Loaded(float[] Heights, byte[] Types, Image HeightImage, Image KindImage, Image ColourImage, TerrainQuadtree Tree);

    public AtlasWorld(DatCollection dats, ModelCache models, Texture2DArray? ground, CellBuilder? cells = null)
    {
        _dats = dats;
        _models = models;
        _ground = ground;
        _cells = cells;
        Name = "AtlasWorld";
        OwnWorld3D = true;
        Msaa3D = Msaa.Msaa4X;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        PositionalShadowAtlasSize = 0;
        AddChild(new WorldEnvironment
        {
            Environment = _air = new Godot.Environment
            {
                FogMode = Godot.Environment.FogModeEnum.Depth,
                FogLightColor = Haze,
                FogDensity = 1,
                FogSkyAffect = 0,
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = Sea,
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Color.FromHtml("#B9C4DA"),
                AmbientLightEnergy = 0.75f,
            },
        });
        _sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-48, -40, 0), // from the north-west, as maps are shaded
            LightColor = Color.FromHtml("#FFF3DC"),
            LightEnergy = 1.5f,
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            ShadowOpacity = 0.75f,
            ShadowBlur = 0.8f,
        };
        AddChild(_sun);
        AddChild(_camera);
        AddChild(_modelRoot);
        AddChild(_effects = new Virindi.Effects.FixedEffects(Virindi.Effects.EffectResources.For(dats, models), models)
        {
            Most = 80,
            Centre = () => ToGodot(_target.X, _target.Y, _targetHeight),
        });

        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/atlas_terrain.gdshader") };
        _patches = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = PatchMesh() };
        AddChild(new MultiMeshInstance3D
        {
            Name = "Ground",
            Multimesh = _patches,
            MaterialOverride = _material,
            CustomAabb = new Aabb(new Vector3(-Half, -100, -Half), new Vector3(MetresAcross, 1500, MetresAcross)),
        });
    }

    /// <summary>The ground is there to look at.</summary>
    public bool Ready3D => _tree is not null;
    /// <summary>Landblocks whose trees and buildings are still to come.</summary>
    public int Waiting { get; private set; }
    /// <summary>The picture changed: names over it move with it.</summary>
    public event Action? Moved;

    /// <summary>Asks for a new picture.</summary>
    public void Redraw() => _draws = Math.Max(_draws, 2);

    // ------------------------------------------------------------------ reading the world

    /// <summary>The loading makes pictures with the engine: quitting in the middle of it must wait, or the game crashes on its way out.</summary>
    public override void _ExitTree()
    {
        try { _loading?.Wait(); } catch (AggregateException) { }
    }

    /// <summary>Starts reading the world's ground, once, off the main thread (about a second).</summary>
    public void Begin()
    {
        if (_loading is not null || _tree is not null) return;
        _loading = Task.Run(() =>
        {
            var grid = TerrainGrid.LoadWorld(_dats);
            var library = new TextureLibrary(_dats.Portal, _dats.HighRes, preferHighRes: false);
            var textures = TerrainTextures.Load(_dats.Portal, library, out _);
            var tints = textures is null ? TerrainColours.Fallback : TerrainColours.FromTextures(textures, 1.05f);
            var heights = new float[Side * Side];
            var types = new byte[Side * Side];
            var kinds = new byte[Side * Side * 2];
            var colours = new byte[Side * Side * 3];
            Array.Fill(types, (byte)TerrainType.WaterDeepSea);
            Parallel.For(0, Side, y =>
            {
                for (int x = 0; x < Side; x++)
                {
                    int o = y * Side + x;
                    int type = (int)TerrainType.WaterDeepSea;
                    bool road = false;
                    if (x < grid.VerticesX && y < grid.VerticesY)
                    {
                        int i = grid.Index(x, y);
                        heights[o] = grid.Heights[i];
                        type = grid.Types[i];
                        road = grid.Roads[i] && !TerrainGrid.IsWater((byte)type);
                    }
                    types[o] = (byte)type;
                    kinds[o * 2] = (byte)(road ? TextureCache.RoadLayer : type);
                    kinds[o * 2 + 1] = (byte)(TerrainGrid.IsWater((byte)type) ? 255 : 0);
                    var (r, g, b) = road ? tints.Road : tints[type];
                    colours[o * 3] = (byte)Math.Clamp(r * 255, 0, 255);
                    colours[o * 3 + 1] = (byte)Math.Clamp(g * 255, 0, 255);
                    colours[o * 3 + 2] = (byte)Math.Clamp(b * 255, 0, 255);
                }
            });
            var raw = new byte[heights.Length * 4];
            Buffer.BlockCopy(heights, 0, raw, 0, raw.Length);
            var colour = Image.CreateFromData(Side, Side, false, Image.Format.Rgb8, colours);
            colour.GenerateMipmaps();
            return new Loaded(heights, types, Image.CreateFromData(Side, Side, false, Image.Format.Rf, raw),
                Image.CreateFromData(Side, Side, false, Image.Format.Rg8, kinds), colour, new TerrainQuadtree(heights, Side, 24f));
        });
    }

    /// <summary>For previews: waits for the ground.</summary>
    public void WaitForGround()
    {
        Begin();
        try { _loading?.Wait(); } catch (AggregateException) { }
        TakeGround();
    }

    private void TakeGround()
    {
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        if (!done.IsCompletedSuccessfully)
        {
            GD.PushWarning($"The map's ground could not be read: {done.Exception?.GetBaseException().Message}");
            return;
        }
        var w = done.Result;
        _heights = w.Heights;
        _types = w.Types;
        _tree = w.Tree;
        _material.SetShaderParameter("heights", ImageTexture.CreateFromImage(w.HeightImage));
        _material.SetShaderParameter("kinds", ImageTexture.CreateFromImage(w.KindImage));
        _material.SetShaderParameter("colours", ImageTexture.CreateFromImage(w.ColourImage));
        if (_ground is not null) _material.SetShaderParameter("layers", _ground);
        _material.SetShaderParameter("top_level", (float)(w.Tree.Levels - 1));
        Redraw();
    }

    /// <summary>A flat square of 16 by 16 quads, a corner at the origin; vertices say which quad they are.</summary>
    private static ArrayMesh PatchMesh()
    {
        const int n = TerrainQuadtree.PatchQuads;
        var vertices = new Vector3[(n + 1) * (n + 1)];
        for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++) vertices[y * (n + 1) + x] = new Vector3(x, 0, y);
        var indices = new List<int>(n * n * 6);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int a = y * (n + 1) + x, b = a + 1, c = a + n + 1, d = c + 1;
                indices.AddRange([a, b, d, a, d, c]);
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>The ground's height at a global point, metres.</summary>
    public float HeightAt(float x, float y)
    {
        if (_heights is null) return 0;
        float cx = Math.Clamp(x / 24f, 0, Side - 1.001f), cy = Math.Clamp(y / 24f, 0, Side - 1.001f);
        int ix = (int)cx, iy = (int)cy;
        float fx = cx - ix, fy = cy - iy;
        float H(int a, int b) => _heights[b * Side + a];
        return (H(ix, iy) * (1 - fx) + H(ix + 1, iy) * fx) * (1 - fy) + (H(ix, iy + 1) * (1 - fx) + H(ix + 1, iy + 1) * fx) * fy;
    }

    /// <summary>The kind of ground at a global point.</summary>
    public TerrainType TypeAt(float x, float y) => _types is null ? TerrainType.WaterDeepSea
        : (TerrainType)_types[Math.Clamp((int)MathF.Round(y / 24f), 0, Side - 1) * Side + Math.Clamp((int)MathF.Round(x / 24f), 0, Side - 1)];

    public static Vector3 ToGodot(float x, float y, float z) => new(x - Half, z, Half - y);

    // ------------------------------------------------------------------ the camera

    private AtlasView _view = AtlasView.Isometric;
    private SysVector2 _target = new(Half, Half), _wantTarget = new(Half, Half);
    private float _span = 30000, _wantSpan = 30000;          // metres of ground up the screen
    private float _yaw, _wantYaw, _pitch = 0.75f, _wantPitch = 0.75f; // radians; yaw 0 looks north, pitch down from level
    private float _fov = 20, _targetHeight;

    public SysVector2 Target => _wantTarget;
    public float Span => _wantSpan;
    public float Yaw => _yaw;

    public AtlasView View
    {
        get => _view;
        set
        {
            _view = value;
            _wantPitch = value switch { AtlasView.TopDown => MathF.PI / 2 - 0.0005f, AtlasView.Orbit => 0.42f, _ => 0.72f };
            if (value == AtlasView.TopDown) _wantYaw = 0;
            if (value == AtlasView.Orbit) _wantSpan = Math.Min(_wantSpan, 4000);
        }
    }

    /// <summary>Goes to a point, at a span of its own when given; at once, or gliding there.</summary>
    public void GoTo(float x, float y, float? span = null, bool atOnce = false)
    {
        _wantTarget = new(Math.Clamp(x, 0, MetresAcross), Math.Clamp(y, 0, MetresAcross));
        if (span is { } s) _wantSpan = Math.Clamp(s, Closest, Farthest);
        if (atOnce) { _target = _wantTarget; _span = _wantSpan; _yaw = _wantYaw; _pitch = _wantPitch; _targetHeight = float.NaN; }
        Redraw();
    }

    public void Turn(float yaw, float pitch)
    {
        if (_view == AtlasView.TopDown) pitch = 0;
        _wantYaw += yaw;
        if (pitch != 0) _wantPitch = Math.Clamp(_wantPitch + pitch, _view == AtlasView.Orbit ? 0.12f : 0.45f, 1.5f);
        Redraw();
    }

    public void FaceNorth()
    {
        _wantYaw = 0;
        _yaw = MathF.IEEERemainder(_yaw, MathF.Tau); // the short way round
        Redraw();
    }

    /// <summary>Zooms by a factor (below 1 is closer), keeping the ground under <paramref name="about"/> where it is.</summary>
    public void Zoom(float factor, Vector2? about = null)
    {
        float span = Math.Clamp(_wantSpan * factor, Closest, Farthest);
        if (about is { } p && Pick(p) is { } g)
        {
            var still = new SysVector2(g.X, g.Y);
            float by = span / _span; // from where the view is now, not where it was going
            var middle = still + (_target - still) * by;
            // The middle must lie on the ground: slide it along the line of sight to where it does.
            float height = g.Z + (_targetHeight - g.Z) * by;
            var ahead = new SysVector2(MathF.Sin(_yaw), MathF.Cos(_yaw)) / MathF.Tan(_pitch);
            var on = middle;
            for (int i = 0; i < 5; i++) on = middle + ahead * (height - HeightAt(on.X, on.Y));
            _wantTarget = Within(on);
        }
        _wantSpan = span;
        Redraw();
    }

    /// <summary>Drags the ground from one screen point to another.</summary>
    public void Drag(Vector2 from, Vector2 to)
    {
        if (OnPlane(from, _targetHeight) is not { } a || OnPlane(to, _targetHeight) is not { } b) return;
        var d = new SysVector2(a.X - b.X, a.Y - b.Y);
        if (d.Length() > _span * 2) return; // up at the horizon a pixel is miles
        _target = Within(_target + d);
        _wantTarget = Within(_wantTarget + d);
        Redraw();
    }

    private static SysVector2 Within(SysVector2 p) => SysVector2.Clamp(p, SysVector2.Zero, new SysVector2(MetresAcross));

    private SysVector3? OnPlane(Vector2 screen, float height)
    {
        var from = _camera.ProjectRayOrigin(screen);
        var way = _camera.ProjectRayNormal(screen);
        if (way.Y > -0.01f) return null;
        var p = from + way * ((height - from.Y) / way.Y);
        return new SysVector3(p.X + Half, Half - p.Z, height);
    }

    /// <summary>The ground under a screen point, or null (the sky, or off the world).</summary>
    public SysVector3? Pick(Vector2 screen)
    {
        float h = float.IsNaN(_targetHeight) ? 0 : _targetHeight;
        SysVector3? hit = null;
        for (int i = 0; i < 6; i++) // the plane at the height found, until it settles
        {
            hit = OnPlane(screen, h);
            if (hit is not { } p) return null;
            h = (h + HeightAt(p.X, p.Y)) / 2;
        }
        return hit is { X: >= 0 and <= MetresAcross, Y: >= 0 and <= MetresAcross } g ? g with { Z = HeightAt(g.X, g.Y) } : null;
    }

    /// <summary>Where a place is on the picture, or null when it is behind or out of it.</summary>
    public Vector2? Show(float x, float y, float lift = 0)
    {
        var at = ToGodot(x, y, HeightAt(x, y) + lift);
        if (_camera.IsPositionBehind(at)) return null;
        var p = _camera.UnprojectPosition(at);
        return p.X < -40 || p.Y < -40 || p.X > Size.X + 40 || p.Y > Size.Y + 40 ? null : p;
    }

    public bool ShowGrid { set { _material.SetShaderParameter("grid", value); Redraw(); } }
    public bool ShowContours { set { _material.SetShaderParameter("contours", value); Redraw(); } }
    public bool Shadows { set { _sun.ShadowEnabled = value; Redraw(); } }
    private bool _showTrees = true, _showBuildings = true;
    public bool ShowTrees { set { _showTrees = value; _stale = true; } }
    public bool ShowBuildings { set { _showBuildings = value; _stale = true; } }

    public override void _Process(double delta)
    {
        TakeGround();
        if (_tree is null || Size.X < 8 || Size.Y < 8 || GetParent() is CanvasItem { } shown && !shown.IsVisibleInTree())
        {
            RenderTargetUpdateMode = UpdateMode.Disabled;
            return;
        }
        Glide((float)Math.Min(delta, 0.1));
        LoadModels();
        PlayEffects();
        if (_draws <= 0) return;
        _draws--;
        PlaceCamera();
        SelectGround();
        RenderTargetUpdateMode = UpdateMode.Once;
        Moved?.Invoke();
    }

    /// <summary>The portals and lifestones to draw: the server's own, so not in the landblocks.</summary>
    public void SetLandmarks(List<Landmark> landmarks)
    {
        _landmarks = landmarks;
        _landmarksStale = true;
    }

    /// <summary>Flames, smoke and portals near the middle of a close view. While any play, every frame is drawn.</summary>
    private void PlayEffects()
    {
        bool close = _span < EffectsWithin;
        if (!close)
        {
            if (_effects.Keys.Any()) _effects.Clear();
            _landmarksStale = true;
            return;
        }
        _effects.Range = Math.Clamp(_span * 1.3f, 60, 400);
        if (SysVector2.Distance(_landmarksFor, _target) > LandmarkReach / 3) _landmarksStale = true;
        if (_landmarksStale && _heights is not null)
        {
            _landmarksStale = false;
            _landmarksFor = _target;
            _effects.Set("landmarks", null, _landmarks.Where(m => SysVector2.Distance(new(m.At.X, m.At.Y), _target) < LandmarkReach && m.ShowsOutside(_dats, _cells, _models.Library)).Select(m =>
            {
                float z = m.HeightIn(_cells) is var h && float.IsNaN(h) ? HeightAt(m.At.X, m.At.Y) : h;
                return new Virindi.Effects.FixedEffects.Spot(m.SetupId, new Transform3D(new Basis(Vector3.Up, -m.Heading).Scaled(Vector3.One * m.Scale), ToGodot(m.At.X, m.At.Y, z)), m.Portal, Model: true);
            }).ToList());
        }
        foreach (var key in _effects.Keys.OfType<(int, int)>().ToList()) if (!_inView.Contains(key)) _effects.Remove(key);
        foreach (var key in _inView)
            if (_blocks.TryGetValue(key, out var block) && block.Effects.Length > 0 && !_effects.Keys.Contains(key)) _effects.Set(key, null, block.Effects);
        if (_effects.Running > 0) Redraw();
    }

    private void Glide(float dt)
    {
        float k = 1 - MathF.Exp(-dt * 11);
        float far = (_wantTarget - _target).Length() / _span;
        bool moving = far > 0.0004f || MathF.Abs(_wantSpan / _span - 1) > 0.0008f || MathF.Abs(_wantYaw - _yaw) > 0.0006f || MathF.Abs(_wantPitch - _pitch) > 0.0006f;
        if (moving)
        {
            _target += (_wantTarget - _target) * k;
            _span *= MathF.Pow(_wantSpan / _span, k);
            _yaw += (_wantYaw - _yaw) * k;
            _pitch += (_wantPitch - _pitch) * k;
            Redraw();
        }
        else (_target, _span, _yaw, _pitch) = (_wantTarget, _wantSpan, _wantYaw, _wantPitch);
        float wantFov = _view == AtlasView.Orbit ? 50 : 20;
        if (_fov != wantFov)
        {
            _fov = MathF.Abs(wantFov - _fov) < 0.1f ? wantFov : _fov + (wantFov - _fov) * k;
            Redraw();
        }
        float ground = HeightAt(_target.X, _target.Y);
        if (float.IsNaN(_targetHeight)) _targetHeight = ground;
        else if (MathF.Abs(ground - _targetHeight) > 0.05f) { _targetHeight += (ground - _targetHeight) * k; Redraw(); }
    }

    private void PlaceCamera()
    {
        float distance = _span / 2 / MathF.Tan(Mathf.DegToRad(_fov) / 2);
        var look = ToGodot(_target.X, _target.Y, _targetHeight);
        var back = new Vector3(-MathF.Sin(_yaw) * MathF.Cos(_pitch), MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Cos(_pitch));
        var eye = look + back * distance;
        // Low over hills the eye must stay above them.
        float under = HeightAt(eye.X + Half, Half - eye.Z) + 3;
        if (eye.Y < under) eye.Y = under;
        _camera.Fov = _fov;
        _camera.Near = Math.Max(0.5f, distance * (_view == AtlasView.Orbit ? 0.02f : 0.3f));
        _camera.Far = distance * 3 + 25000;
        var up = new Vector3(MathF.Sin(_yaw), 0, -MathF.Cos(_yaw));
        _camera.LookAtFromPosition(eye, look, _pitch > 1.2f ? up : Vector3.Up);
        _sun.DirectionalShadowMaxDistance = distance + _span * (_view == AtlasView.Orbit ? 1.2f : 1.1f);
        // Shadows are for trees and houses; from high up they'd only be noise.
        _sun.ShadowOpacity = 0.75f * (1 - Mathf.SmoothStep(ModelsWithin * 0.7f, ModelsWithin, _span));
        // Looking across the land there is a sky, and the far hills fade into it; from above, only the sea.
        bool across = _view == AtlasView.Orbit;
        _air.BackgroundColor = across ? Haze : Sea;
        _air.FogEnabled = across;
        _air.FogDepthBegin = distance + _span * 2;
        _air.FogDepthEnd = distance + _span * 5 + 14000;
        _material.SetShaderParameter("eye", eye);
    }

    private void SelectGround()
    {
        // Level 0's reach: where its 24 m quads get smaller than about 7 pixels.
        float reach = 24f * Size.Y / (2 * MathF.Tan(Mathf.DegToRad(_fov) / 2)) / 7f;
        reach = MathF.Max(reach, _tree!.LeastReach);
        _material.SetShaderParameter("nearest", reach);
        var planes = _camera.GetFrustum();
        bool Visible(SysVector3 min, SysVector3 max)
        {
            foreach (var plane in planes) // normals point out: gone when the nearest corner is outside one
            {
                var corner = new Vector3(plane.Normal.X > 0 ? min.X - Half : max.X - Half, plane.Normal.Y > 0 ? min.Z : max.Z, plane.Normal.Z > 0 ? Half - max.Y : Half - min.Y);
                if (plane.DistanceTo(corner) > 0) return false;
            }
            return true;
        }
        var eye = _camera.Position;
        _tree.Select(new SysVector3(eye.X + Half, Half - eye.Z, eye.Y), reach, Visible, _selected);
        int n = _selected.Count;
        if (_patches.InstanceCount < n) { _patches.InstanceCount = Math.Max(256, n * 3 / 2); _buffer = new float[_patches.InstanceCount * 16]; }
        for (int i = 0; i < n; i++)
        {
            var p = _selected[i];
            int o = i * 16;
            _buffer[o] = _buffer[o + 5] = _buffer[o + 10] = 1;
            (_buffer[o + 12], _buffer[o + 13], _buffer[o + 14]) = (p.X, p.Y, p.Level);
        }
        if (n > 0) _patches.Buffer = _buffer;
        _patches.VisibleInstanceCount = n;
    }

    // ------------------------------------------------------------------ trees and buildings

    private readonly record struct Item(uint Model, Transform3D At);
    private sealed record Block(Item[] Buildings, Item[] Trees, Item[] Rooms, Virindi.Effects.FixedEffects.Spot[] Effects);
    /// <summary>How close the view must be for particles: farther off a flame is less than a pixel, and nothing moves.</summary>
    private const float EffectsWithin = 420;
    private readonly Virindi.Effects.FixedEffects _effects;
    private List<Landmark> _landmarks = new();
    private bool _landmarksStale;
    private SysVector2 _landmarksFor;
    private const float LandmarkReach = 900;
    private readonly ConcurrentDictionary<AcClient.Core.Dat.Models.ModelMesh, uint> _roomIds = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<uint, AcClient.Core.Dat.Models.ModelMesh> _rooms = new();
    private bool _roomsShown;
    private readonly ConcurrentDictionary<(int, int), Block> _blocks = new();
    private readonly Dictionary<uint, MultiMeshInstance3D> _drawn = new();
    private readonly Queue<uint> _toMake = new();
    private readonly Dictionary<uint, ArrayMesh?> _meshes = new();
    private List<(int X, int Y)> _inView = new();
    private volatile (int, int)[] _wanted = [];
    private Task? _reader;
    private SceneryGenerator? _scenery;
    private bool _stale;
    private int _blocksAtBuild;
    private double _sinceBuild;

    /// <summary>Works out the landblocks in view, reads them in the background, and puts their models up.</summary>
    private void LoadModels()
    {
        _sinceBuild += GetProcessDeltaTime();
        if (_span > ModelsWithin)
        {
            if (_inView.Count > 0) { _inView = new(); _wanted = []; Waiting = 0; Build(); }
            return;
        }
        var view = BlocksInView();
        if (!view.SequenceEqual(_inView))
        {
            _inView = view;
            _wanted = view.Where(b => !_blocks.ContainsKey(b)).ToArray();
            _stale = true;
            if (_blocks.Count > 3000) // keep what is near, let the rest go
                foreach (var key in _blocks.Keys.Except(view.Select(v => (v.X, v.Y))).ToList()) _blocks.TryRemove(key, out _);
        }
        if (_wanted.Length > 0 && _reader is null or { IsCompleted: true }) _reader = Task.Run(Read);
        int have = _inView.Count(b => _blocks.ContainsKey(b));
        Waiting = _inView.Count - have;
        if (have != _blocksAtBuild) _stale = true;

        // Models the picture needs and that aren't made yet: a few milliseconds' worth a frame.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool made = false;
        while (_toMake.Count > 0 && clock.Elapsed.TotalMilliseconds < BudgetMs)
        {
            uint id = _toMake.Dequeue();
            if (_meshes.ContainsKey(id)) continue;
            _meshes[id] = id >= RoomIds ? _cells?.MeshFor(_rooms[id]) : _models.Get(id);
            made = true;
        }
        if (made) _stale = true;
        if (_span < RoomsWithin != _roomsShown) { _roomsShown = !_roomsShown; _stale = true; }
        if (_stale && _sinceBuild > (Waiting > 0 || _toMake.Count > 0 ? 0.25 : 0.05)) { _blocksAtBuild = have; Build(); }
        Waiting += _toMake.Count > 0 ? 1 : 0;
    }

    /// <summary>The landblocks whose ground may be on screen, nearest the middle first.</summary>
    private List<(int X, int Y)> BlocksInView()
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var corner in new[] { Vector2.Zero, new Vector2(Size.X, 0), new Vector2(0, Size.Y), Size })
        {
            var p = OnPlane(corner, _targetHeight) is { } hit && SysVector2.Distance(new(hit.X, hit.Y), _target) < _span * 2.5f ? new SysVector2(hit.X, hit.Y)
                : _target + new SysVector2(MathF.Sin(_yaw), MathF.Cos(_yaw)) * _span * 2.5f; // at the horizon: only so far
            (minX, minY, maxX, maxY) = (Math.Min(minX, p.X), Math.Min(minY, p.Y), Math.Max(maxX, p.X), Math.Max(maxY, p.Y));
        }
        int x0 = Math.Max(0, (int)(minX / 192 - 0.3f)), x1 = Math.Min(254, (int)(maxX / 192 + 0.3f)), y0 = Math.Max(0, (int)(minY / 192 - 0.3f)), y1 = Math.Min(254, (int)(maxY / 192 + 0.3f));
        var list = new List<(int X, int Y)>();
        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) list.Add((x, y));
        float tx = _target.X / 192 - 0.5f, ty = _target.Y / 192 - 0.5f;
        float Far((int X, int Y) b) => (b.X - tx) * (b.X - tx) + (b.Y - ty) * (b.Y - ty);
        list.Sort((a, b) => Far(a) != Far(b) ? Far(a).CompareTo(Far(b)) : a.CompareTo(b));
        if (list.Count > MostBlocks) list.RemoveRange(MostBlocks, list.Count - MostBlocks);
        return list;
    }

    private void Read()
    {
        try { _scenery ??= new SceneryGenerator(_dats); } catch (Exception) { /* no trees, then */ }
        while (_wanted is { Length: > 0 } wanted)
        {
            foreach (var key in wanted)
            {
                if (_wanted != wanted) break; // the view moved on
                if (_blocks.ContainsKey(key)) continue;
                _blocks[key] = ReadBlock(key.Item1, key.Item2);
            }
            if (_wanted == wanted) _wanted = [];
        }
    }

    private Block ReadBlock(int bx, int by)
    {
        Item At(uint model, SysVector3 o, System.Numerics.Quaternion q, float scale)
        {
            var turn = q.LengthSquared() > 1e-8f ? new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized() : Quaternion.Identity;
            return new Item(model, new Transform3D(new Basis(turn).Scaled(Vector3.One * scale), ToGodot(bx * 192f + o.X, by * 192f + o.Y, o.Z)));
        }
        var buildings = new List<Item>();
        var trees = new List<Item>();
        var rooms = new List<Item>();
        try
        {
            if (_dats.GetLandblockInfo(bx, by) is { } info)
            {
                foreach (var p in info.Buildings.Concat(info.Objects)) buildings.Add(At(p.ModelId, p.Origin, p.Orientation, 1));
                // The rooms seen through the buildings' doors, and what stands in them. Cellars and
                // dungeons under the town are never seen from out here.
                var lift = new SysVector3(0, 0, CellBuilder.FloorLift);
                if (_cells is not null && info.SeenFromOutside.Count > 0)
                    foreach (var (cell, mesh) in _cells.Library.GetCells(bx, by))
                    {
                        if (!info.SeenFromOutside.Contains((ushort)cell.Id)) continue;
                        if (mesh is not null) rooms.Add(At(RoomId(mesh), cell.Frame.Origin + lift, cell.Frame.Orientation, 1));
                        foreach (var o in cell.StaticObjects)
                            if (BuildingWalls.Hold(info, _models.Library, o.Frame.Origin)) rooms.Add(At(o.ModelId, o.Frame.Origin + lift, o.Frame.Orientation, 1));
                    }
            }
            if (_scenery is not null)
                foreach (var s in _scenery.Generate(bx, by)) trees.Add(At(s.ModelId, s.Origin, s.Orientation, s.Scale));
            // Read and decode what the models need here, not while drawing.
            foreach (uint id in buildings.Concat(trees).Concat(rooms).Select(i => i.Model).Distinct())
                if (_warm.TryAdd(id, true))
                    foreach (var mesh in id >= RoomIds ? [_rooms[id]] : _models.Library.GetSetupParts(id).Select(p => p.mesh))
                        foreach (var sub in mesh.Submeshes) _models.Textures?.Library.GetSurface(sub.SurfaceId);
        }
        catch (Exception) { /* a damaged block shows what was read of it */ }
        var effects = new List<Virindi.Effects.FixedEffects.Spot>();
        try
        {
            foreach (var i in buildings.Concat(trees).Concat(rooms))
                if (Virindi.Effects.FixedEffects.HasEffect(_models.Library, i.Model)) effects.Add(new(i.Model, i.At));
        }
        catch (Exception) { /* no flames, then */ }
        return new Block(buildings.ToArray(), trees.ToArray(), rooms.ToArray(), effects.ToArray());
    }

    /// <summary>A room's shape has no model id of its own: one is made up, above all real ones.</summary>
    private uint RoomId(AcClient.Core.Dat.Models.ModelMesh mesh) // the reading task only
    {
        if (_roomIds.TryGetValue(mesh, out uint id)) return id;
        id = RoomIds + (uint)_roomIds.Count;
        _rooms[id] = mesh;
        return _roomIds[mesh] = id;
    }

    private readonly ConcurrentDictionary<uint, bool> _warm = new();

    /// <summary>One MultiMesh per model, holding every place it stands in view.</summary>
    private void Build()
    {
        _stale = false;
        _sinceBuild = 0;
        var places = new Dictionary<uint, List<Transform3D>>();
        void Add(Item[] items)
        {
            foreach (var item in items)
            {
                if (!places.TryGetValue(item.Model, out var list)) places[item.Model] = list = new();
                list.Add(item.At);
            }
        }
        foreach (var key in _inView)
        {
            if (!_blocks.TryGetValue(key, out var block)) continue;
            if (_showBuildings) Add(block.Buildings);
            if (_showBuildings && _roomsShown) Add(block.Rooms);
            if (_showTrees) Add(block.Trees);
        }
        foreach (uint gone in _drawn.Keys.Where(id => !places.ContainsKey(id)).ToList())
        {
            _drawn[gone].QueueFree();
            _drawn.Remove(gone);
        }
        foreach (var (id, list) in places)
        {
            if (!_meshes.TryGetValue(id, out var mesh)) { if (!_toMake.Contains(id)) _toMake.Enqueue(id); continue; }
            if (mesh is null) continue;
            if (!_drawn.TryGetValue(id, out var node))
            {
                node = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh } };
                _drawn[id] = node;
                _modelRoot.AddChild(node);
            }
            var buffer = new float[list.Count * 12];
            for (int i = 0; i < list.Count; i++)
            {
                var (b, o, k) = (list[i].Basis, list[i].Origin, i * 12);
                (buffer[k], buffer[k + 1], buffer[k + 2], buffer[k + 3]) = (b.X.X, b.Y.X, b.Z.X, o.X);
                (buffer[k + 4], buffer[k + 5], buffer[k + 6], buffer[k + 7]) = (b.X.Y, b.Y.Y, b.Z.Y, o.Y);
                (buffer[k + 8], buffer[k + 9], buffer[k + 10], buffer[k + 11]) = (b.X.Z, b.Y.Z, b.Z.Z, o.Z);
            }
            node.Multimesh.InstanceCount = list.Count;
            node.Multimesh.Buffer = buffer;
        }
        Redraw();
    }

    /// <summary>The map was closed: its trees and buildings go; the ground stays for the next time.</summary>
    public void Rest()
    {
        _effects.Clear();
        _landmarksStale = true;
        _wanted = [];
        _inView = new();
        _blocks.Clear();
        _toMake.Clear();
        _meshes.Clear();
        foreach (var node in _drawn.Values) node.QueueFree();
        _drawn.Clear();
        RenderTargetUpdateMode = UpdateMode.Disabled;
    }
}
