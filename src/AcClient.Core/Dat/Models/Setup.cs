using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Models;

/// <summary>Setup header flags (ACE SetupFlags).</summary>
[Flags]
public enum SetupFlags : uint
{
    None = 0,
    HasParent = 0x1,
    HasDefaultScale = 0x2,
    AllowFreeHeading = 0x4,
    HasPhysicsBSP = 0x8,
}

/// <summary>A vertical collision cylinder: base centre (object space, AC axes), radius and height.</summary>
public readonly record struct CylSphere(Vector3 Origin, float Radius, float Height);

/// <summary>A collision sphere: centre (object space, AC axes) and radius.</summary>
public readonly record struct CollisionSphere(Vector3 Origin, float Radius);

/// <summary>Where a held thing attaches: a part of the model and a frame relative to that part.</summary>
public readonly record struct HoldingLocation(int Part, PartFrame Frame);

/// <summary>
/// A light a model gives off (a torch, a lamp): where, in object space, its colour (0 to 1, red green
/// blue), how strong it is at the source, how far it reaches in metres, and its cone (0 shines all round).
/// </summary>
public readonly record struct SetupLight(Vector3 Origin, Vector3 Colour, float Intensity, float Falloff, float ConeAngle);

/// <summary>
/// A multi-part model (portal file 0x02xxxxxx): a list of GfxObj parts, their placement frames,
/// collision cylinders and spheres, size, and the default animation, motion, sound and script tables.
/// </summary>
public sealed class Setup
{
    public uint Id { get; private init; }
    public SetupFlags Flags { get; private init; }
    /// <summary>GfxObj ids (0x01xxxxxx), one per part.</summary>
    public IReadOnlyList<uint> Parts { get; private init; } = [];
    /// <summary>Per-part parent index (0xFFFFFFFF for none); empty unless HasParent.</summary>
    public IReadOnlyList<uint> ParentIndex { get; private init; } = [];
    /// <summary>Per-part scale applied to the GfxObj's vertices; empty unless HasDefaultScale.</summary>
    public IReadOnlyList<Vector3> DefaultScale { get; private init; } = [];
    /// <summary>Placement frames read, keyed by placement id (0 = Default). May be partial, see <see cref="PlacementsComplete"/>.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<PartFrame>> Placements { get; private init; } = new Dictionary<int, IReadOnlyList<PartFrame>>();
    /// <summary>False if reading stopped early at a placement with an unreadable hook (then the fields after the placements are 0).</summary>
    public bool PlacementsComplete { get; private init; }
    /// <summary>Where held items attach, keyed by parent location (1 right hand, 2 left hand, 3 shield, ...).</summary>
    public IReadOnlyDictionary<int, HoldingLocation> HoldingLocations { get; private init; } = new Dictionary<int, HoldingLocation>();

    /// <summary>Collision cylinders (trees, posts); used when the setup has no physics BSP.</summary>
    public IReadOnlyList<CylSphere> CylSpheres { get; private init; } = [];
    /// <summary>Collision spheres (creatures, small objects); used when there are no cylinders or BSP.</summary>
    public IReadOnlyList<CollisionSphere> Spheres { get; private init; } = [];
    /// <summary>The lights it gives off; none for most models.</summary>
    public IReadOnlyList<SetupLight> Lights { get; private init; } = [];
    public float Height { get; private init; }
    public float Radius { get; private init; }
    public float StepUpHeight { get; private init; }
    public float StepDownHeight { get; private init; }
    /// <summary>Animation (0x03…) played when there is no motion table, or 0.</summary>
    public uint DefaultAnimation { get; private init; }
    public uint DefaultScript { get; private init; }
    /// <summary>Motion table (0x09…) used when the server names none, or 0.</summary>
    public uint DefaultMotionTable { get; private init; }
    public uint DefaultSoundTable { get; private init; }
    public uint DefaultScriptTable { get; private init; }

    /// <summary>The Default placement (id 0), else the first one read; empty if there are none.</summary>
    public IReadOnlyList<PartFrame> DefaultFrames =>
        Placements.TryGetValue(0, out var frames) ? frames : Placements.Values.FirstOrDefault() ?? [];

    /// <summary>The placement of a thing standing in the world.</summary>
    public const int Resting = 0x65;

    /// <summary>
    /// How the model stands when nothing says otherwise: its Resting placement, else the Default one.
    /// Scenery and rooms' furniture stand so; a mine's timber frames are sunk to half their height
    /// into the floor in their Default placement.
    /// </summary>
    public IReadOnlyList<PartFrame> RestingFrames =>
        Placements.TryGetValue(Resting, out var frames) && frames.Count > 0 ? frames : DefaultFrames;

    /// <summary>Parses a Setup file. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static Setup Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        var flags = (SetupFlags)r.ReadUInt32();

        int numParts = r.CheckedCount(r.ReadUInt32(), 4);
        var parts = new uint[numParts];
        for (int i = 0; i < numParts; i++) parts[i] = r.ReadUInt32();

        var parents = new uint[(flags & SetupFlags.HasParent) != 0 ? numParts : 0];
        for (int i = 0; i < parents.Length; i++) parents[i] = r.ReadUInt32();

        var scales = new Vector3[(flags & SetupFlags.HasDefaultScale) != 0 ? numParts : 0];
        for (int i = 0; i < scales.Length; i++) scales[i] = r.ReadVector3();

        var holding = ReadLocations(ref r);
        SkipLocations(ref r); // connection points

        var placements = new Dictionary<int, IReadOnlyList<PartFrame>>();
        int placementCount = r.CheckedCount((uint)r.ReadInt32(), 8);
        for (int p = 0; p < placementCount; p++)
        {
            int key = r.ReadInt32();
            var frames = new PartFrame[numParts];
            for (int i = 0; i < numParts; i++) frames[i] = r.ReadFrame();
            placements[key] = frames;
            try { Animation.AnimationHooks.SkipList(ref r); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                // Keep the frames we have; the fields after the placements can't be found.
                return new Setup
                {
                    Id = id, Flags = flags, Parts = parts, ParentIndex = parents, DefaultScale = scales,
                    Placements = placements, PlacementsComplete = false, HoldingLocations = holding,
                };
            }
        }

        var cylSpheres = new CylSphere[r.CheckedCount(r.ReadUInt32(), 20)];
        for (int i = 0; i < cylSpheres.Length; i++) cylSpheres[i] = new CylSphere(r.ReadVector3(), r.ReadSingle(), r.ReadSingle());
        var spheres = new CollisionSphere[r.CheckedCount(r.ReadUInt32(), 16)];
        for (int i = 0; i < spheres.Length; i++) spheres[i] = new CollisionSphere(r.ReadVector3(), r.ReadSingle());
        float height = r.ReadSingle(), radius = r.ReadSingle(), stepUp = r.ReadSingle(), stepDown = r.ReadSingle();
        r.Skip(16 + 16); // sorting and selection spheres
        // Lights: int key, frame, colour (ARGB), intensity, falloff, cone angle.
        var lights = new SetupLight[r.CheckedCount((uint)r.ReadInt32(), 48)];
        for (int i = 0; i < lights.Length; i++)
        {
            r.ReadInt32();
            var at = r.ReadFrame().Origin;
            uint argb = r.ReadUInt32();
            lights[i] = new SetupLight(at, new Vector3((argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF) / 255f, r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        }

        return new Setup
        {
            Id = id, Flags = flags, Parts = parts, ParentIndex = parents, DefaultScale = scales,
            Placements = placements, PlacementsComplete = true, HoldingLocations = holding, CylSpheres = cylSpheres, Spheres = spheres,
            Lights = lights, Height = height, Radius = radius, StepUpHeight = stepUp, StepDownHeight = stepDown,
            DefaultAnimation = r.ReadUInt32(), DefaultScript = r.ReadUInt32(), DefaultMotionTable = r.ReadUInt32(),
            DefaultSoundTable = r.ReadUInt32(), DefaultScriptTable = r.ReadUInt32(),
        };
    }

    /// <summary>int count, then (int key, int part id, Frame) each.</summary>
    private static Dictionary<int, HoldingLocation> ReadLocations(ref PacketReader r)
    {
        int count = r.CheckedCount((uint)r.ReadInt32(), 4 + 4 + 28);
        var locations = new Dictionary<int, HoldingLocation>(count);
        for (int i = 0; i < count; i++)
        {
            int key = r.ReadInt32(), part = r.ReadInt32();
            locations[key] = new HoldingLocation(part, r.ReadFrame());
        }
        return locations;
    }

    /// <summary>int count, then (int key, int part id, Frame) each.</summary>
    private static void SkipLocations(ref PacketReader r)
    {
        int count = r.CheckedCount((uint)r.ReadInt32(), 4 + 4 + 28);
        r.Skip(count * (4 + 4 + 28));
    }
}
