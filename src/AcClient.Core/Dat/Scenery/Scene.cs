using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// One possible scenery object of a <see cref="Scene"/>, with the rules for whether and how it is
/// placed around a terrain vertex.
/// </summary>
/// <param name="ObjectId">The model: a GfxObj (0x01) or Setup (0x02).</param>
/// <param name="BaseOrigin">Offset from the vertex before displacement (z is replaced by the ground height).</param>
/// <param name="BaseOrientation">Orientation used when the object is neither rotated nor aligned.</param>
/// <param name="Frequency">Chance (0..1) the object appears at a given vertex.</param>
/// <param name="DisplaceX">Maximum random displacement along x, in metres.</param>
/// <param name="DisplaceY">Maximum random displacement along y, in metres.</param>
/// <param name="MaxRotation">Maximum random heading, in degrees.</param>
/// <param name="MinSlope">Lowest allowed ground normal z (1 = flat).</param>
/// <param name="MaxSlope">Highest allowed ground normal z.</param>
/// <param name="Align">Non-zero: face down the slope instead of a random heading.</param>
/// <param name="WeenieObject">Non-zero: spawned by the server, not by the client.</param>
public sealed record SceneObjectDesc(
    uint ObjectId,
    Vector3 BaseOrigin,
    Quaternion BaseOrientation,
    float Frequency,
    float DisplaceX,
    float DisplaceY,
    float MinScale,
    float MaxScale,
    float MaxRotation,
    float MinSlope,
    float MaxSlope,
    uint Align,
    uint Orient,
    uint WeenieObject);

/// <summary>A scenery scene (portal.dat 0x12xxxxxx): the objects that may grow around one terrain vertex.</summary>
public sealed class Scene
{
    private Scene(uint id, SceneObjectDesc[] objects)
    {
        Id = id;
        Objects = objects;
    }

    public uint Id { get; }
    public IReadOnlyList<SceneObjectDesc> Objects { get; }

    public static Scene Parse(byte[] data)
    {
        const int bytesPerObject = 4 + 28 + 8 * 4 + 3 * 4;
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        uint count = r.ReadUInt32();
        if ((long)count * bytesPerObject > r.Remaining)
            throw new InvalidDataException($"Scene {id:X8} claims {count} objects but has {r.Remaining} bytes left.");

        var objects = new SceneObjectDesc[count];
        for (int i = 0; i < objects.Length; i++)
        {
            uint objectId = r.ReadUInt32();
            var origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float w = r.ReadSingle(), x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
            objects[i] = new SceneObjectDesc(objectId, origin, new Quaternion(x, y, z, w),
                Frequency: r.ReadSingle(),
                DisplaceX: r.ReadSingle(), DisplaceY: r.ReadSingle(),
                MinScale: r.ReadSingle(), MaxScale: r.ReadSingle(),
                MaxRotation: r.ReadSingle(),
                MinSlope: r.ReadSingle(), MaxSlope: r.ReadSingle(),
                Align: r.ReadUInt32(), Orient: r.ReadUInt32(), WeenieObject: r.ReadUInt32());
        }
        return new Scene(id, objects);
    }
}
