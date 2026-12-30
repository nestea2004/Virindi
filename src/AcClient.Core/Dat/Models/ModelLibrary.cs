using System.Numerics;

namespace AcClient.Core.Dat.Models;

/// <summary>
/// Loads and caches GfxObj meshes and Setups from the portal dat. Never throws on bad files:
/// failed loads return null (or an empty part list) and record a reason in <see cref="Failures"/>.
/// Thread-safe.
/// </summary>
public sealed class ModelLibrary
{
    private readonly Func<uint, byte[]?> _read;
    private readonly Dictionary<uint, ModelMesh?> _meshes = new();
    private readonly Dictionary<uint, ModelMesh?> _filled = new();
    private readonly Dictionary<uint, Setup?> _setups = new();
    private readonly Dictionary<(uint Id, bool Insides), IReadOnlyList<(ModelMesh mesh, Matrix4x4 transform)>> _composed = new();
    private readonly Dictionary<uint, string> _failures = new();
    private readonly Dictionary<uint, bool> _degrades = new();
    private readonly HashSet<uint> _hidden = new();
    private readonly object _lock = new();

    public ModelLibrary(DatDatabase portal) : this(portal.Read) { }

    /// <summary>Uses any file source (e.g. a test fixture) that returns bytes by id, or null.</summary>
    public ModelLibrary(Func<uint, byte[]?> read) => _read = read;

    /// <summary>Why each failed id could not be loaded.</summary>
    public IReadOnlyDictionary<uint, string> Failures { get { lock (_lock) return new Dictionary<uint, string>(_failures); } }

    public string? FailureReason(uint id) { lock (_lock) return _failures.GetValueOrDefault(id); }

    /// <summary>The triangulated mesh of a GfxObj (0x01xxxxxx), or null if missing or unparseable.</summary>
    public ModelMesh? GetGfxObj(uint id)
    {
        lock (_lock)
        {
            if (_meshes.TryGetValue(id, out var cached)) return cached;
            var mesh = Load(id, data => BuildDrawn(GfxObj.Parse(data)));
            _meshes[id] = mesh;
            return mesh;
        }
    }

    /// <summary>The same with the insides the dats leave out drawn too (see <see cref="ModelMesh.Build(GfxObj, bool)"/>): loose armor and clothes.</summary>
    public ModelMesh? GetFilledGfxObj(uint id)
    {
        lock (_lock)
        {
            if (_filled.TryGetValue(id, out var cached)) return cached;
            return _filled[id] = Load(id, data => BuildDrawn(GfxObj.Parse(data), insides: true));
        }
    }

    /// <summary>
    /// True if the GfxObj's degrade table says the client never draws it (see
    /// <see cref="GfxObjDegradeInfo.NeverDrawn"/>): editor markers, invisible walls, placeholder parts.
    /// Such GfxObjs load as a mesh with their bounds but no triangles. Collision is unaffected.
    /// </summary>
    public bool IsNeverDrawn(uint gfxObjId)
    {
        lock (_lock) { GetGfxObj(gfxObjId); return _hidden.Contains(gfxObjId); }
    }

    private ModelMesh BuildDrawn(GfxObj gfx, bool insides = false)
    {
        var mesh = ModelMesh.Build(gfx, insides);
        if (gfx.DIDDegrade == 0 || !IsNeverDrawnTable(gfx.DIDDegrade)) return mesh;
        _hidden.Add(gfx.Id);
        return new ModelMesh { GfxObjId = mesh.GfxObjId, Submeshes = [], BoundsMin = mesh.BoundsMin, BoundsMax = mesh.BoundsMax };
    }

    private bool IsNeverDrawnTable(uint degradeId)
    {
        if (_degrades.TryGetValue(degradeId, out bool hidden)) return hidden;
        // An unreadable table is ignored: draw the GfxObj as is.
        hidden = Load(degradeId, GfxObjDegradeInfo.Parse)?.NeverDrawn ?? false;
        return _degrades[degradeId] = hidden;
    }

    /// <summary>The parsed Setup (0x02xxxxxx), or null if missing or unparseable.</summary>
    public Setup? GetSetup(uint id)
    {
        lock (_lock)
        {
            if (_setups.TryGetValue(id, out var cached)) return cached;
            var setup = Load(id, Setup.Parse);
            _setups[id] = setup;
            return setup;
        }
    }

    /// <summary>
    /// The parts of a setup in its default placement, each with an object-space transform
    /// (row-vector: scale * rotation * translation). A bare GfxObj id yields one identity part.
    /// Empty (0) parts and parts whose GfxObj fails to load are left out. Empty if the setup itself can't be loaded.
    /// </summary>
    /// <remarks>
    /// AC placement and animation frames are already object-relative: the client (and ACE's
    /// PartArray.UpdateParts) combines each part frame with the object frame directly and never
    /// walks <see cref="Setup.ParentIndex"/>, so no parent chaining is applied here.
    /// </remarks>
    /// <param name="insides">With the insides the dats leave out (<see cref="GetFilledGfxObj"/>).</param>
    public IReadOnlyList<(ModelMesh mesh, Matrix4x4 transform)> GetSetupParts(uint setupId, bool insides = false)
    {
        lock (_lock)
        {
            if (_composed.TryGetValue((setupId, insides), out var cached)) return cached;
            var parts = Compose(setupId, insides);
            _composed[(setupId, insides)] = parts;
            return parts;
        }
    }

    private List<(ModelMesh, Matrix4x4)> Compose(uint id, bool insides)
    {
        var result = new List<(ModelMesh, Matrix4x4)>();
        if ((id >> 24) == 0x01)
        {
            if (Part(id) is { } single) result.Add((single, Matrix4x4.Identity));
            return result;
        }

        if (GetSetup(id) is not { } setup) return result;
        var frames = setup.RestingFrames;
        for (int i = 0; i < setup.Parts.Count; i++)
        {
            if (setup.Parts[i] == 0 || Part(setup.Parts[i]) is not { } mesh) continue;
            var frame = i < frames.Count ? frames[i] : PartFrame.Identity;
            var scale = i < setup.DefaultScale.Count ? setup.DefaultScale[i] : Vector3.One;
            result.Add((mesh, frame.ToMatrix(scale)));
        }
        return result;

        ModelMesh? Part(uint part) => insides ? GetFilledGfxObj(part) : GetGfxObj(part);
    }

    private T? Load<T>(uint id, Func<byte[], T> parse) where T : class
    {
        try
        {
            var data = _read(id);
            if (data is null) { _failures[id] = "not in dat"; return null; }
            return parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            _failures[id] = $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }
}
