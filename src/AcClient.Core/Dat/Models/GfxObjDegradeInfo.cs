namespace AcClient.Core.Dat.Models;

/// <summary>One level of a degrade (LOD) table: the GfxObj drawn up to <see cref="MaxDist"/> metres (0 = nothing).</summary>
public readonly record struct GfxObjDegradeLevel(uint GfxObjId, uint DegradeMode, float MinDist, float IdealDist, float MaxDist);

/// <summary>
/// A GfxObj degrade table (portal file 0x11xxxxxx): the detail levels a GfxObj is replaced by as the
/// viewer moves away. The client draws the first level whose <see cref="GfxObjDegradeLevel.MaxDist"/>
/// covers the viewer distance; a level with GfxObj id 0 draws nothing. Almost every table ends in
/// such an empty level at FLT_MAX.
/// </summary>
public sealed class GfxObjDegradeInfo
{
    public uint Id { get; private init; }
    public IReadOnlyList<GfxObjDegradeLevel> Levels { get; private init; } = [];

    /// <summary>
    /// True when no level that has a model is used at any distance above 0, so the client never draws
    /// the GfxObj. Editor-only objects use this: start-position arrows (0x010028CA), invisible walls
    /// and placeholder attachment parts have a full-detail level with MaxDist 0 followed by the empty level.
    /// </summary>
    public bool NeverDrawn => Levels.Count > 0 && !Levels.Any(l => l.GfxObjId != 0 && l.MaxDist > 0);

    /// <summary>Parses a degrade table. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static GfxObjDegradeInfo Parse(byte[] data)
    {
        var r = new Net.PacketReader(data);
        uint id = r.ReadUInt32();
        int count = r.CheckedCount(r.ReadUInt32(), 20);
        var levels = new GfxObjDegradeLevel[count];
        for (int i = 0; i < count; i++)
            levels[i] = new GfxObjDegradeLevel(r.ReadUInt32(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        return new GfxObjDegradeInfo { Id = id, Levels = levels };
    }
}
