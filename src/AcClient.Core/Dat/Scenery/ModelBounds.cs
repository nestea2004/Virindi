using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// The collision shapes the client uses to decide whether a scenery object fits inside its
/// landblock (PhysicsObj::obj_within_block): the Setup's sorting sphere, cylinders and spheres,
/// and whether any part has a physics BSP.
/// </summary>
internal sealed class ModelBounds
{
    /// <summary>Bounds that never reject (GfxObjs, and Setups this reader cannot decode).</summary>
    public static readonly ModelBounds None = new(false, Vector3.Zero, 0f, [], 0);

    private ModelBounds(bool hasPhysicsBsp, Vector3 sortCenter, float sortRadius, (Vector3 Low, float Radius)[] cylinders, int sphereCount)
    {
        HasPhysicsBsp = hasPhysicsBsp;
        SortCenter = sortCenter;
        SortRadius = sortRadius;
        Cylinders = cylinders;
        SphereCount = sphereCount;
    }

    public bool HasPhysicsBsp { get; }
    public Vector3 SortCenter { get; }
    public float SortRadius { get; }
    public (Vector3 Low, float Radius)[] Cylinders { get; }
    public int SphereCount { get; }

    /// <summary>The client's obj_within_block test for an object at this landblock-local position.</summary>
    public bool WithinBlock(Vector3 origin, Quaternion orientation)
    {
        const float block = Landblock.Size;
        var center = origin + Vector3.Transform(SortCenter, orientation);

        if (HasPhysicsBsp)
            return center.X >= SortRadius && center.Y >= SortRadius
                && center.X < block - SortRadius && center.Y < block - SortRadius;

        if (Cylinders.Length > 0)
        {
            foreach (var (low, radius) in Cylinders)
            {
                var p = origin + Vector3.Transform(low, orientation);
                if (p.X < radius || p.Y < radius || p.X >= block - radius || p.Y >= block - radius) return false;
            }
            return true;
        }

        var test = SphereCount > 0 ? center : origin;
        float r = SphereCount > 0 ? SortRadius : 0f;
        return test.X >= r && test.Y >= r && test.X < block - r && test.Y < block - r;
    }

    /// <summary>Reads a model's bounds; GfxObjs and undecodable Setups get <see cref="None"/>.</summary>
    public static ModelBounds Load(DatDatabase portal, uint modelId)
    {
        if ((modelId >> 24) != 0x02) return None;
        var data = portal.Read(modelId);
        if (data is null) return None;
        try { return ParseSetup(data, portal); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { return None; }
    }

    private static ModelBounds ParseSetup(byte[] data, DatDatabase portal)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        uint flags = r.ReadUInt32();
        int parts = Count(ref r, 4);
        var partIds = new uint[parts];
        for (int i = 0; i < parts; i++) partIds[i] = r.ReadUInt32();
        if ((flags & 0x1) != 0) r.Skip(parts * 4);  // parent indices
        if ((flags & 0x2) != 0) r.Skip(parts * 12); // default scales
        r.Skip(Count(ref r, 36) * 36); // holding locations: key, part, frame
        r.Skip(Count(ref r, 36) * 36); // connection points

        for (int n = Count(ref r, 8); n > 0; n--)
        {
            r.ReadInt32();         // placement key
            r.Skip(parts * 28);    // part frames
            if (r.ReadUInt32() != 0) return None; // animation hooks: not decoded
        }

        var cylinders = new (Vector3, float)[Count(ref r, 20)];
        for (int i = 0; i < cylinders.Length; i++)
        {
            var low = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float radius = r.ReadSingle();
            r.ReadSingle(); // height
            cylinders[i] = (low, radius);
        }
        int spheres = Count(ref r, 16);
        r.Skip(spheres * 16);
        r.Skip(4 * 4); // height, radius, step up, step down
        var sortCenter = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float sortRadius = r.ReadSingle();

        bool physicsBsp = partIds.Any(id => portal.Read(id) is { Length: >= 8 } gfx
            && (BitConverter.ToUInt32(gfx, 4) & 0x1) != 0);
        return new ModelBounds(physicsBsp, sortCenter, sortRadius, cylinders, spheres);
    }

    private static int Count(ref PacketReader r, int minBytesEach)
    {
        int n = r.ReadInt32();
        if (n < 0 || (long)n * minBytesEach > r.Remaining) throw new InvalidDataException($"Bad count {n} at {r.Position - 4}.");
        return n;
    }
}
