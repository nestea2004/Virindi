using AcClient.Core.Dat;
using AcClient.Core.Dat.Scenery;
using Godot;

namespace Virindi.World;

/// <summary>
/// Streams outdoor terrain around a point: one mesh per 192x192 landblock, built from the cell
/// dat's 9x9 height grid and textured with the region's ground textures (blended per corner by
/// Shaders/terrain.gdshader), with the landblock's buildings and fixed objects on it. Without
/// textures the ground falls back to a colour per terrain type.
/// <para>
/// Collision is built on demand (<see cref="EnsureCollisionAround"/>), one static body per
/// landblock on layer 1 holding the ground, buildings, fixed objects, scenery and indoor cells,
/// with shapes shared through <see cref="CollisionCache"/>.
/// </para>
/// </summary>
public partial class Terrain : Node3D
{
    private const int Nearby = 2; // landblocks in each direction: a 5x5 area
    private readonly DatCollection _dats;
    private readonly ModelCache _models;
    private readonly CellBuilder? _cells;
    private readonly SceneryGenerator? _scenery;
    private readonly Dictionary<(int, int), Node3D> _blocks = new();
    private readonly Dictionary<(int, int), IReadOnlyList<SceneryObject>> _sceneryPlaced = new();
    private readonly Dictionary<(int, int), ulong> _collided = new(); // landblock -> process frame its collision was built
    private CollisionCache? _collision;
    private readonly Material _material;
    private readonly bool _textured;
    private readonly Virindi.Effects.FixedEffects? _fixed;
    private readonly Virindi.Effects.EffectResources? _effects;
    /// <summary>The lasting effects of the world's own objects around the camera.</summary>
    public Virindi.Effects.FixedEffects? FixedEffects => _fixed;
    private (int X, int Y)? _centre;
    // Landblocks still to build, nearest first: built a few milliseconds' worth per frame so arriving
    // somewhere (logging in, a portal) never freezes the screen.
    private readonly List<(int X, int Y)> _pending = new();
    private const double BuildBudgetMs = 5;
    private const double HurryBudgetMs = 40; // while the portal tunnel hides the world

    /// <summary>
    /// The world is hidden (portal space): build much more per frame, so the destination is ready
    /// sooner. A frame then takes longer, but only the tunnel is on screen.
    /// </summary>
    public bool Hurry { get; set; }

    /// <summary>
    /// A dungeon landblock: interior cells only, no outdoor ground. Nothing around it can be seen
    /// from inside, so only it is loaded, not the 5x5 area outdoors needs.
    /// </summary>
    public bool IsDungeon(int x, int y) =>
        _dats.GetLandblockInfo(x, y) is { NumCells: > 0 } && _dats.GetLandblock(x, y) is { } block && IsFlatAtSeaLevel(block);
    // Blocks whose dat data, models and textures a background task has already read and decoded,
    // so building them here is only the Godot side. Bumping the generation abandons a stale task.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), bool> _warm = new();
    private int _generation;
    private SceneryGenerator? _backgroundScenery;
    private volatile bool _warming;
    private IEnumerator<bool>? _building;           // the block being built, a step per call
    private (int X, int Y)? _buildingKey;
    private static readonly bool InteriorDetail = !OS.GetCmdlineUserArgs().Contains("--full-interiors");
    private readonly RoomCulling? _culling = CullRooms ? new RoomCulling() : null;
    private static readonly bool CullRooms = !OS.GetCmdlineUserArgs().Contains("--all-rooms");
    private static readonly bool BatchScenery = !OS.GetCmdlineUserArgs().Contains("--single-scenery");
    private static readonly bool TraceBuilds = OS.GetCmdlineUserArgs().Contains("--trace-builds");

    public Terrain(DatCollection dats, ModelCache models, Texture2DArray? groundTextures, CellBuilder? cells = null)
    {
        _dats = dats;
        _models = models;
        _cells = cells;
        try { _scenery = new SceneryGenerator(dats); }
        catch (Exception ex) { GD.PushWarning($"Scenery unavailable: {ex.Message}"); }
        Name = "Terrain";
        if (_culling is not null) AddChild(_culling);
        // Flames, smoke and the like on the world's own objects ("--no-fixed-effects": without, to compare).
        if (!OS.GetCmdlineUserArgs().Contains("--no-fixed-effects"))
            AddChild(_fixed = new Virindi.Effects.FixedEffects(_effects = Virindi.Effects.EffectResources.For(dats, models), models));
        _textured = groundTextures is not null;
        if (groundTextures is not null)
        {
            var shader = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/terrain.gdshader") };
            shader.SetShaderParameter("layers", groundTextures);
            _material = shader;
        }
        else
        {
            _material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 1f, DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Lambert, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        }
    }

    /// <summary>What hides the rooms out of sight; null with "--all-rooms".</summary>
    internal RoomCulling? Culling => _culling;

    /// <summary>The indoor cell builder, if interiors are shown.</summary>
    public CellBuilder? Cells => _cells;

    /// <summary>Collision shapes, created on first use and shared with the cell builder.</summary>
    private readonly Dictionary<(int, int), IReadOnlyDictionary<uint, uint>> _restricted = new();

    /// <summary>The landblock's cells that belong to a house, indoors and out, each with the house's guid; remembered per block.</summary>
    public IReadOnlyDictionary<uint, uint> RestrictedCells(int x, int y)
    {
        if (_restricted.TryGetValue((x, y), out var known)) return known;
        var cells = new Dictionary<uint, uint>();
        if (x is >= 0 and < 255 && y is >= 0 and < 255 && _dats.GetLandblockInfo(x, y) is { } info)
        {
            foreach (var (cell, house) in info.Restrictions) if (cell != 0) cells[cell] = house;
            if (info.NumCells > 0 && _cells?.Library is { } library)
                foreach (var cell in library.ReadCells(x, y)) if (cell.RestrictionObj != 0) cells[cell.Id] = cell.RestrictionObj;
        }
        return _restricted[(x, y)] = cells;
    }

    public CollisionCache Collision => _collision ??= _cells?.Collision ?? new CollisionCache(_dats);

    /// <summary>Landblocks whose collision exists so far.</summary>
    public int CollisionBlockCount => _collided.Count;

    /// <summary>
    /// True when the landblock is loaded and its collision was built at least <paramref name="settleFrames"/>
    /// frames ago (new bodies join the physics space on its next step).
    /// </summary>
    public bool HasCollision(int x, int y, int settleFrames = 0) =>
        _collided.TryGetValue((x, y), out ulong built) && Engine.GetProcessFrames() - built >= (ulong)settleFrames;

    /// <summary>
    /// Builds collision for the loaded landblock (x, y) now, and for at most
    /// <paramref name="neighbourBudget"/> of its 8 loaded neighbours, so the cost is spread over frames.
    /// </summary>
    public void EnsureCollisionAround(int x, int y, int neighbourBudget = 1)
    {
        BuildCollision(x, y);
        for (int dx = -1; dx <= 1 && neighbourBudget > 0; dx++)
        for (int dy = -1; dy <= 1 && neighbourBudget > 0; dy++)
            if (BuildCollision(x + dx, y + dy)) neighbourBudget--;
    }

    /// <summary>Builds one landblock's collision body if it is loaded and has none yet; true if built.</summary>
    private bool BuildCollision(int bx, int by)
    {
        if (_collided.ContainsKey((bx, by)) || !_blocks.TryGetValue((bx, by), out var node)) return false;
        _collided[(bx, by)] = Engine.GetProcessFrames();
        var cache = Collision;
        var body = CollisionCache.NewBody("Collision");

        var block = _dats.GetLandblock(bx, by);
        var holes = block is null ? null : HolesIn(block);
        if (block is not null && node.GetNodeOrNull("Ground") is not null)
            body.AddChild(new CollisionShape3D { Shape = GroundShape(block, holes), Name = "Ground" });

        if (_dats.GetLandblockInfo(bx, by) is { } info)
        {
            foreach (var placed in info.Buildings)
            {
                var at = Placement(placed.Origin, placed.Orientation);
                var turn = placed.Orientation.LengthSquared() > 1e-8f ? System.Numerics.Quaternion.Normalize(placed.Orientation) : System.Numerics.Quaternion.Identity;
                var place = System.Numerics.Matrix4x4.CreateFromQuaternion(turn) * System.Numerics.Matrix4x4.CreateTranslation(placed.Origin);
                if (cache.Library.Get(placed.ModelId).Mesh is { } mesh && holes?.OpenUnderside(mesh, place) is { } opened)
                    body.AddChild(new CollisionShape3D { Shape = CollisionCache.Concave(opened), Transform = at });
                else cache.AddObject(body, placed.ModelId, at);
            }
            foreach (var placed in info.Objects)
                cache.AddObject(body, placed.ModelId, Placement(placed.Origin, placed.Orientation));
        }

        foreach (var item in _sceneryPlaced.GetValueOrDefault((bx, by)) ?? [])
            cache.AddObject(body, item.ModelId, Placement(item.Origin, item.Orientation), item.Scale);

        if (_cells is { } interiors)
        {
            var rooms = CollisionCache.NewRoomBody("Room collision");
            if (interiors.AddCollision(rooms, body, bx, by) > 0) node.AddChild(rooms);
            else rooms.Free();
        }
        node.AddChild(body);
        if (OpenGroundIn(bx, by) is { } open)
        {
            var over = CollisionCache.NewBody("Collision over rooms", CollisionCache.GroundOverRoomsLayer);
            over.AddChild(new CollisionShape3D { Shape = GroundShape(block!, holes, onlyCut: true), Name = "Ground over rooms" });
            node.AddChild(over);
        }
        return true;
    }

    /// <summary>A landblock-local AC origin and orientation as a Godot transform.</summary>
    private static Transform3D Placement(System.Numerics.Vector3 o, System.Numerics.Quaternion q)
    {
        var rotation = q.LengthSquared() > 1e-8f ? new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized() : Quaternion.Identity;
        return new Transform3D(new Basis(rotation), new Vector3(o.X, o.Z, -o.Y));
    }

    /// <summary>Where the ground is left out for rooms below it; null in a landblock without rooms.</summary>
    private GroundHoles? HolesIn(Landblock block) =>
        _cells is { } cells && cells.Library.GetCells(block.X, block.Y).Count > 0 ? new GroundHoles(cells.Library, block.X, block.Y) : null;

    // Of blocks read ahead, by ground triangle: what is cut out with nothing over it. Empty for nearly all.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int X, int Y), IReadOnlyDictionary<Corners, List<System.Numerics.Vector3>>> _bare = new();

    private readonly record struct Corners((int X, int Y) A, (int X, int Y) B, (int X, int Y) C);

    /// <summary>The ground's triangles, split per cell as AC does, wound clockwise as seen from above.</summary>
    private static IEnumerable<Corners> GroundTriangles(Landblock block)
    {
        for (int x = 0; x < Landblock.VerticesPerSide - 1; x++)
        for (int y = 0; y < Landblock.VerticesPerSide - 1; y++)
            if (TerrainGeometry.IsSWtoNECut(block.X, block.Y, x, y))
            {
                yield return new((x, y), (x + 1, y + 1), (x + 1, y));
                yield return new((x, y), (x, y + 1), (x + 1, y + 1));
            }
            else
            {
                yield return new((x, y), (x, y + 1), (x + 1, y));
                yield return new((x + 1, y), (x, y + 1), (x + 1, y + 1));
            }
    }

    /// <summary>Where rooms take the ground away in the open (<see cref="GroundHoles.Bare"/>). Up to 0.1 s in a big town: done while reading ahead.</summary>
    private IReadOnlyDictionary<Corners, List<System.Numerics.Vector3>> BareGround(Landblock block) => _bare.GetOrAdd((block.X, block.Y), _ =>
    {
        var found = new Dictionary<Corners, List<System.Numerics.Vector3>>();
        if (HolesIn(block) is not { } holes) return found;
        if (_dats.GetLandblockInfo(block.X, block.Y) is { } info)
            foreach (var placed in info.Buildings.Concat(info.Objects))
            {
                var at = GroundHoles.Placed(placed.Origin, placed.Orientation);
                if (placed.ModelId >> 24 == 0x02)
                    foreach (var (part, own) in _models.Library.GetSetupParts(placed.ModelId)) holes.AddCover(part, own * at);
                else if (_models.Library.GetGfxObj(placed.ModelId) is { } model) holes.AddCover(model, at);
            }
        System.Numerics.Vector3 V((int X, int Y) p) => new(p.X * Landblock.CellSize, p.Y * Landblock.CellSize, _dats.Region.HeightOf(block.HeightIndexAt(p.X, p.Y)));
        foreach (var t in GroundTriangles(block))
            if (holes.Bare(V(t.A), V(t.B), V(t.C)) is { } bare) found[t] = bare;
        return found;
    });

    private readonly Dictionary<(int X, int Y), OpenGround?> _openGround = new();

    /// <summary>The ground of a landblock that rooms take away in the open, which is solid to a player outdoors; null in nearly all.</summary>
    public OpenGround? OpenGroundIn(int bx, int by)
    {
        if (_openGround.TryGetValue((bx, by), out var known)) return known;
        OpenGround? open = null;
        if (_cells is not null && _dats.GetLandblock(bx, by) is { } block && !IsFlatAtSeaLevel(block) && BareGround(block) is { Count: > 0 } bare)
        {
            System.Numerics.Vector3 V((int X, int Y) p) => new(p.X * Landblock.CellSize, p.Y * Landblock.CellSize, _dats.Region.HeightOf(block.HeightIndexAt(p.X, p.Y)));
            open = new OpenGround(bare.SelectMany(t => t.Value.Select(w => V(t.Key.A) * w.X + V(t.Key.B) * w.Y + V(t.Key.C) * w.Z)), HolesIn(block)!.WaysIn);
        }
        return _openGround[(bx, by)] = open;
    }

    private static System.Numerics.Vector3 ToAc(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>The ground as triangles, split per cell exactly as AC (and <see cref="BuildMesh"/>) does.</summary>
    /// <param name="onlyCut">Instead, whole, those triangles that rooms cut into.</param>
    private ConcavePolygonShape3D GroundShape(Landblock block, GroundHoles? holes, bool onlyCut = false)
    {
        const int n = Landblock.VerticesPerSide;
        var region = _dats.Region;
        Vector3 V(int x, int y) => new(x * Landblock.CellSize, region.HeightOf(block.HeightIndexAt(x, y)), -y * Landblock.CellSize);
        var faces = new List<Vector3>((n - 1) * (n - 1) * 6);
        void Tri((int X, int Y) a, (int X, int Y) b, (int X, int Y) c)
        {
            Vector3 va = V(a.X, a.Y), vb = V(b.X, b.Y), vc = V(c.X, c.Y);
            var left = holes?.Cut(ToAc(va), ToAc(vb), ToAc(vc));
            if (onlyCut && left is null) return;
            if (left is not null && !onlyCut)
                foreach (var w in left) faces.Add(va * w.X + vb * w.Y + vc * w.Z);
            else { faces.Add(va); faces.Add(vb); faces.Add(vc); }
        }
        foreach (var t in GroundTriangles(block)) Tri(t.A, t.B, t.C);
        return new ConcavePolygonShape3D { Data = faces.ToArray(), BackfaceCollision = true };
    }

    /// <summary>Landblocks queued but not built yet.</summary>
    public int PendingBlocks => _pending.Count + (_building is null ? 0 : 1);

    /// <summary>
    /// The same, of the 5x5 area round the centre: what an arrival waits for. Those farther out (a long
    /// <see cref="Radius"/>) come in afterwards, far enough off not to be missed.
    /// </summary>
    public int PendingNearby => PendingWithin(Nearby);

    public int PendingWithin(int radius)
    {
        if (_centre is not { } c) return PendingBlocks;
        bool Near((int X, int Y) k) => Math.Max(Math.Abs(k.X - c.X), Math.Abs(k.Y - c.Y)) <= radius;
        return _pending.Count(Near) + (_buildingKey is { } key && Near(key) ? 1 : 0);
    }

    /// <summary>How many landblocks are shown in each direction outdoors (the view distance). May change at any time.</summary>
    public int Radius
    {
        get => _wanted;
        set
        {
            if (_wanted == value) return;
            _wanted = value;
            if (_centre is not { } c) return;
            _centre = null;
            LoadAround(c.X, c.Y);
            DropBeyond(_radius); // shorter: seen at once, not when the player next moves
        }
    }
    private int _wanted = Nearby;

    /// <summary>
    /// Makes sure the landblocks around (x, y) exist and drops ones far away. The block (x, y)
    /// itself is queued first, then its neighbours. All are built over the next frames.
    /// </summary>
    public void LoadAround(int x, int y)
    {
        if (_centre == (x, y)) return;
        _centre = (x, y);

        _pending.Clear();
        int radius = IsDungeon(x, y) ? 0 : _wanted;
        _radius = radius;
        for (int dx = -radius; dx <= radius; dx++)
        for (int dy = -radius; dy <= radius; dy++)
        {
            int bx = x + dx, by = y + dy;
            if (bx is < 0 or > 254 || by is < 0 or > 254 || _blocks.ContainsKey((bx, by)) || _buildingKey == (bx, by)) continue;
            _pending.Add((bx, by));
        }
        _pending.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        int Distance((int X, int Y) k) => Math.Max(Math.Abs(k.X - x), Math.Abs(k.Y - y)) * 100 + Math.Abs(k.X - x) + Math.Abs(k.Y - y);
        StartWarming(_pending.ToArray());

        DropBeyond(radius + 1); // one more than is loaded, so walking to and fro over a border builds nothing twice
        Reposition();
    }

    private void DropBeyond(int radius)
    {
        if (_centre is not { } c) return;
        foreach (var key in _blocks.Keys.Where(k => Math.Abs(k.Item1 - c.X) > radius || Math.Abs(k.Item2 - c.Y) > radius).ToList())
        {
            _blocks[key].QueueFree();
            _blocks.Remove(key);
            _fixed?.Remove(key);
            _sceneryPlaced.Remove(key);
            _collided.Remove(key);
        }
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("landscape loading");
        // Build a block once the background pass has read it (nearest first), not after it has read them all.
        if (_building is null && (_pending.Count == 0 || (_warming && !_warm.ContainsKey(_pending[0])))) return;
        double budget = Hurry ? HurryBudgetMs : BuildBudgetMs;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalMilliseconds < budget)
        {
            if (_building is null)
            {
                if (_pending.Count == 0 || (_warming && !_warm.ContainsKey(_pending[0]))) break;
                _buildingKey = _pending[0];
                _pending.RemoveAt(0);
                if (_blocks.ContainsKey(_buildingKey.Value)) { _buildingKey = null; continue; }
                _building = BuildSteps(_buildingKey.Value.X, _buildingKey.Value.Y).GetEnumerator();
            }
            if (!_building.MoveNext())
            {
                _building.Dispose();
                _building = null;
                _buildingKey = null;
            }
        }
        if (TraceBuilds && clock.Elapsed.TotalMilliseconds > BuildBudgetMs * 2) GD.Print($"slow step {clock.Elapsed.TotalMilliseconds:F1} ms");
    }

    /// <summary>
    /// Reads and decodes, off the main thread, everything the blocks will need (landblock, cells,
    /// building and scenery models, their textures), nearest first. The core libraries cache it all.
    /// </summary>
    private void StartWarming((int X, int Y)[] blocks)
    {
        int generation = ++_generation;
        _warming = true;
        var models = _models.Library;
        var effects = _effects;
        var textures = _models.Textures?.Library;
        var cells = _cells?.Library;
        _backgroundScenery ??= _scenery is null ? null : new SceneryGenerator(_dats); // its own caches: not shared across threads
        var scenery = _backgroundScenery;
        System.Threading.Tasks.Task.Run(() =>
        {
            var seenSurfaces = new HashSet<uint>();
            void Model(uint id, bool furnishing = false)
            {
                if (furnishing) _models.PrepareFurnishing(id);
                else _models.Prepare(id);
                if (id >> 24 == 0x02 && models.GetSetup(id) is { DefaultScript: not 0 } lasting) effects?.Read(lasting.DefaultScript);
                foreach (var (mesh, _) in models.GetSetupParts(id))
                    foreach (var sub in mesh.Submeshes)
                        if (seenSurfaces.Add(sub.SurfaceId)) textures?.GetSurface(sub.SurfaceId);
            }
            foreach (var (bx, by) in blocks)
            {
                if (generation != _generation) return;
                if (_warm.ContainsKey((bx, by))) continue;
                try
                {
                    if (_dats.GetLandblock(bx, by) is { } land)
                    {
                        if (_dats.GetLandblockInfo(bx, by) is { } info)
                            foreach (var placed in info.Buildings.Concat(info.Objects)) Model(placed.ModelId);
                        if (cells is not null)
                            foreach (var (cell, mesh) in cells.GetCells(bx, by))
                            {
                                if (mesh is not null)
                                    foreach (var sub in mesh.Submeshes)
                                        if (seenSurfaces.Add(sub.SurfaceId)) textures?.GetSurface(sub.SurfaceId);
                                foreach (var o in cell.StaticObjects) Model(o.ModelId, furnishing: true);
                            }
                        if (scenery is not null)
                            lock (scenery) foreach (var item in scenery.Generate(bx, by)) Model(item.ModelId);
                        if (cells is not null && !IsFlatAtSeaLevel(land)) BareGround(land);
                    }
                }
                catch (Exception) { } // the main thread builds it anyway and reports what it can't read
                _warm[(bx, by)] = true;
            }
            if (generation == _generation) _warming = false;
        });
    }

    /// <summary>
    /// Builds one landblock a piece at a time (each interior cell, building, object and tree is a
    /// step), so a town arriving never holds up a frame; the block joins the scene when complete.
    /// </summary>
    private IEnumerable<bool> BuildSteps(int bx, int by)
    {
        var block = _dats.GetLandblock(bx, by);
        if (block is null) yield break;
        var node = new Node3D { Name = $"Landblock {bx:X2}{by:X2}" };
        var interiors = _cells?.CreateRoot(bx, by, _culling, IsFlatAtSeaLevel(block));
        if (interiors is not null)
            foreach (var step in _cells!.Fill(interiors, bx, by, InteriorDetail && !IsFlatAtSeaLevel(block))) yield return step;
        // Dungeon landblocks have no outdoor ground: all heights zero and only cells.
        if (interiors is null || !IsFlatAtSeaLevel(block))
        {
            var (ground, bare) = BuildMesh(block);
            node.AddChild(new MeshInstance3D { Mesh = ground, Name = "Ground" });
            if (bare is not null)
            {
                var over = new MeshInstance3D { Mesh = bare, Name = "Ground over rooms" };
                node.AddChild(over);
                if (interiors is RoomBlock rooms) rooms.GroundOver = over;
            }
        }
        yield return true;
        foreach (var step in AddStatics(node, bx, by)) yield return step;
        foreach (var step in AddScenery(node, bx, by)) yield return step;
        if (interiors is not null) node.AddChild(interiors);
        node.Position = AcSpace.ToGodot(new System.Numerics.Vector3(bx * Landblock.Size, by * Landblock.Size, 0));
        if (_blocks.ContainsKey((bx, by)) || !NearCentre(bx, by)) { node.QueueFree(); yield break; } // moved away meanwhile
        AddChild(node);
        _blocks[(bx, by)] = node;
        _fixed?.Set((bx, by), node, EffectSpots(bx, by));
        if (TraceBuilds) GD.Print($"block {bx:X2}{by:X2} done");
    }

    /// <summary>Where the landblock's own objects have a lasting effect: outside, in its rooms, and among the scenery.</summary>
    private IEnumerable<Virindi.Effects.FixedEffects.Spot> EffectSpots(int bx, int by)
    {
        if (_dats.GetLandblockInfo(bx, by) is { } info)
            foreach (var p in info.Buildings.Concat(info.Objects))
                if (Virindi.Effects.FixedEffects.HasEffect(_models.Library, p.ModelId)) yield return new(p.ModelId, Placement(p.Origin, p.Orientation));
        foreach (var s in _sceneryPlaced.GetValueOrDefault((bx, by)) ?? [])
            if (Virindi.Effects.FixedEffects.HasEffect(_models.Library, s.ModelId))
            {
                yield return new(s.ModelId, SceneryTransform(s));
            }
        if (_cells is null) yield break;
        var land = IsDungeon(bx, by) ? null : _dats.GetLandblockInfo(bx, by);
        var lift = new System.Numerics.Vector3(0, 0, CellBuilder.FloorLift);
        foreach (var (cell, _) in _cells.Library.GetCells(bx, by))
            foreach (var o in cell.StaticObjects)
                if (Virindi.Effects.FixedEffects.HasEffect(_models.Library, o.ModelId)) yield return new(o.ModelId, Placement(o.Frame.Origin + lift, o.Frame.Orientation),
                    Hidden: land is not null && !AcClient.Core.World.Map.BuildingWalls.Hold(land, _models.Library, o.Frame.Origin));
    }

    private bool NearCentre(int bx, int by) =>
        _centre is not { } c || (Math.Abs(bx - c.X) <= _radius + 1 && Math.Abs(by - c.Y) <= _radius + 1);

    private int _radius = Nearby;

    /// <summary>Re-places every block after the world origin moves.</summary>
    public void Reposition()
    {
        foreach (var ((bx, by), mesh) in _blocks)
            mesh.Position = AcSpace.ToGodot(new System.Numerics.Vector3(bx * Landblock.Size, by * Landblock.Size, 0));
    }

    /// <summary>The landblock's buildings and fixed objects (wells, rocks, signs), from the cell dat.</summary>
    private IEnumerable<bool> AddStatics(Node3D node, int bx, int by)
    {
        if (_dats.GetLandblockInfo(bx, by) is not { } info) yield break;
        foreach (var placed in info.Buildings.Concat(info.Objects))
        {
            if (_models.Get(placed.ModelId) is not { } mesh) continue;
            var o = placed.Origin;
            var q = placed.Orientation;
            node.AddChild(new MeshInstance3D
            {
                Mesh = mesh,
                // Landblock-local AC (x east, y north, z up) to Godot (y up, -z north).
                Position = new Vector3(o.X, o.Z, -o.Y),
                Quaternion = new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized(),
            });
            // Street lamps, torches and fires light what is round them.
            if (placed.ModelId >> 24 == 0x02 && _models.Library.GetSetup(placed.ModelId) is { Lights.Count: > 0 } lamp)
            {
                var holder = new Node3D { Name = "Lights", Transform = Placement(o, q) };
                foreach (var light in lamp.Lights) holder.AddChild(LampShadows.Mark(DungeonLight.MakeTown(light, indoors: false)));
                node.AddChild(holder);
            }
            yield return true;
        }
    }

    /// <summary>Trees, bushes and rocks, placed by AC's deterministic scenery rules.</summary>
    private IEnumerable<bool> AddScenery(Node3D node, int bx, int by)
    {
        if (_scenery is null) yield break;
        var items = _scenery.Generate(bx, by);
        _sceneryPlaced[(bx, by)] = items;
        SceneryBatch? batch = null;
        foreach (var item in items)
        {
            if (_models.Get(item.ModelId) is not { } mesh) continue;
            var transform = SceneryTransform(item);
            if (BatchScenery)
                (batch ??= new SceneryBatch()).Add(mesh, transform);
            else
                node.AddChild(new MeshInstance3D { Mesh = mesh, Transform = transform });
            yield return true;
        }
        if (batch is not null) node.AddChild(batch);
    }

    private static Transform3D SceneryTransform(SceneryObject item)
    {
        var at = Placement(item.Origin, item.Orientation);
        return new Transform3D(at.Basis.Scaled(Vector3.One * item.Scale), at.Origin);
    }

    /// <summary>Offline viewers report a settled frame for comparison with --all-rooms and --single-scenery.</summary>
    internal void ReportRendering()
    {
        var rooms = FindChildren("Cell *", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().ToArray();
        var batches = _blocks.Values.SelectMany(b => b.GetChildren().OfType<SceneryBatch>()).ToArray();
        var view = GetViewport();
        int Count(Viewport.RenderInfo info) => view.GetRenderInfo(Viewport.RenderInfoType.Visible, info);
        GD.Print($"Render stats: {FindChildren("Distant *", nameof(MeshInstance3D), true, false).Count} interior LODs,  {rooms.Count(r => r.IsVisibleInTree())}/{rooms.Length} rooms, {batches.Sum(b => b.Count)} instances in {batches.Length} batches, {GetTree().GetNodeCount()} nodes, {Count(Viewport.RenderInfo.DrawCallsInFrame)} draws, {Count(Viewport.RenderInfo.PrimitivesInFrame)} primitives");
    }

    /// <summary>Height of the ground at an AC global x/y, if that landblock is loaded.</summary>
    public float? HeightAt(float globalX, float globalY)
    {
        int bx = (int)(globalX / Landblock.Size), by = (int)(globalY / Landblock.Size);
        var block = _dats.GetLandblock(bx, by);
        if (block is null) return null;
        return TerrainGeometry.Height(block, _dats.Region, globalX - bx * Landblock.Size, globalY - by * Landblock.Size);
    }

    /// <summary>The ground, and apart from it what lies over rooms with nothing else hiding them (null for nearly all blocks).</summary>
    private (ArrayMesh Ground, ArrayMesh? Bare) BuildMesh(Landblock block)
    {
        const int n = Landblock.VerticesPerSide;
        var region = _dats.Region;
        var heights = new float[n, n];
        for (int x = 0; x < n; x++)
        for (int y = 0; y < n; y++)
            heights[x, y] = region.HeightOf(block.HeightIndexAt(x, y));

        Vector3 Vertex(int x, int y) => new(x * Landblock.CellSize, heights[x, y], -y * Landblock.CellSize);

        Vector3 Normal(int x, int y)
        {
            float l = heights[Math.Max(x - 1, 0), y], r = heights[Math.Min(x + 1, n - 1), y];
            float s = heights[x, Math.Max(y - 1, 0)], u = heights[x, Math.Min(y + 1, n - 1)];
            return new Vector3(l - r, 2 * Landblock.CellSize, u - s).Normalized();
        }

        var holes = HolesIn(block);
        SurfaceTool NewSurface()
        {
            var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            tool.SetMaterial(_material);
            if (_textured) tool.SetCustomFormat(0, SurfaceTool.CustomFormat.RgbaFloat);
            return tool;
        }
        var ground = NewSurface();
        SurfaceTool? bare = null;
        var bareAt = holes is null ? null : BareGround(block);

        // One texture repeat per 24 m cell; UVs run on across landblocks so the seams match.
        void Triangle((int X, int Y) a, (int X, int Y) b, (int X, int Y) c)
        {
            var corners = new[] { a, b, c };
            var types = new Color(LayerOf(block, a.X, a.Y), LayerOf(block, b.X, b.Y), LayerOf(block, c.X, c.Y), 0);
            void Parts(SurfaceTool st, List<System.Numerics.Vector3> left)
            {
                T Mix<T>(System.Numerics.Vector3 w, Func<(int X, int Y), T> of, Func<T, T, T, System.Numerics.Vector3, T> blend) => blend(of(a), of(b), of(c), w);
                foreach (var w in left)
                {
                    if (_textured)
                    {
                        st.SetCustom(0, types);
                        st.SetColor(new Color(w.X, w.Y, w.Z));
                    }
                    else st.SetColor(Mix(w, p => ColourOf(block, p.X, p.Y), (p, q, r, k) => p * k.X + q * k.Y + r * k.Z));
                    st.SetUV(Mix(w, p => new Vector2(p.X, -p.Y), (p, q, r, k) => p * k.X + q * k.Y + r * k.Z));
                    st.SetNormal(Mix(w, p => Normal(p.X, p.Y), (p, q, r, k) => p * k.X + q * k.Y + r * k.Z).Normalized());
                    st.AddVertex(Mix(w, p => Vertex(p.X, p.Y), (p, q, r, k) => p * k.X + q * k.Y + r * k.Z));
                }
            }
            if (holes?.Cut(ToAc(Vertex(a.X, a.Y)), ToAc(Vertex(b.X, b.Y)), ToAc(Vertex(c.X, c.Y))) is { } rest)
            {
                Parts(ground, rest);
                if (bareAt!.TryGetValue(new(a, b, c), out var open)) Parts(bare ??= NewSurface(), open);
                return;
            }
            var st = ground;
            for (int i = 0; i < 3; i++)
            {
                var (x, y) = corners[i];
                if (_textured)
                {
                    st.SetCustom(0, types);
                    st.SetColor(new Color(i == 0 ? 1 : 0, i == 1 ? 1 : 0, i == 2 ? 1 : 0));
                }
                else
                {
                    st.SetColor(ColourOf(block, x, y));
                }
                st.SetUV(new Vector2(x, -y));
                st.SetNormal(Normal(x, y));
                st.AddVertex(Vertex(x, y));
            }
        }

        foreach (var t in GroundTriangles(block)) Triangle(t.A, t.B, t.C);
        return (ground.Commit(), bare?.Commit());
    }

    private static bool IsFlatAtSeaLevel(Landblock block)
    {
        for (int x = 0; x < Landblock.VerticesPerSide; x++)
        for (int y = 0; y < Landblock.VerticesPerSide; y++)
            if (block.HeightIndexAt(x, y) != 0) return false;
        return true;
    }

    /// <summary>The texture layer for a vertex: its terrain type, or the road layer.</summary>
    private static int LayerOf(Landblock block, int x, int y) =>
        block.IsRoadAt(x, y) ? TextureCache.RoadLayer : (int)block.TypeAt(x, y);

    private static Color ColourOf(Landblock block, int x, int y)
    {
        if (block.IsRoadAt(x, y)) return new Color(0.48f, 0.42f, 0.33f);
        var c = block.TypeAt(x, y) switch
        {
            TerrainType.Grassland or TerrainType.PatchyGrassland => new Color(0.36f, 0.50f, 0.22f),
            TerrainType.LushGrass => new Color(0.28f, 0.48f, 0.18f),
            TerrainType.MarshSparseSwamp => new Color(0.30f, 0.36f, 0.22f),
            TerrainType.MudRichDirt or TerrainType.PackedDirt or TerrainType.PatchyDirt => new Color(0.42f, 0.34f, 0.22f),
            TerrainType.SandYellow => new Color(0.78f, 0.70f, 0.48f),
            TerrainType.SandGrey or TerrainType.SandRockStrewn => new Color(0.62f, 0.60f, 0.54f),
            TerrainType.BarrenRock or TerrainType.SemiBarrenRock or TerrainType.SedimentaryRock => new Color(0.45f, 0.43f, 0.40f),
            TerrainType.ObsidianPlain => new Color(0.18f, 0.17f, 0.20f),
            TerrainType.Snow => new Color(0.92f, 0.94f, 0.97f),
            TerrainType.Ice => new Color(0.75f, 0.85f, 0.92f),
            TerrainType.WaterRunning or TerrainType.WaterStandingFresh => new Color(0.18f, 0.36f, 0.50f),
            TerrainType.WaterShallowSea or TerrainType.WaterShallowStillSea => new Color(0.14f, 0.34f, 0.52f),
            TerrainType.WaterDeepSea => new Color(0.08f, 0.20f, 0.38f),
            _ => new Color(0.4f, 0.4f, 0.4f),
        };
        // A little per-vertex variation so flat areas don't look like plastic.
        float jitter = ((x * 7 + y * 13 + block.X * 3 + block.Y * 5) % 9) / 9f * 0.06f - 0.03f;
        return c.Lightened(jitter);
    }
}
