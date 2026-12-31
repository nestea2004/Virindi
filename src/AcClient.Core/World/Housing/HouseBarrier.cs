using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.World.Housing;

/// <summary>
/// Who may go into a house, as sent with the house and again whenever it changes (RestrictionDB):
/// open to everyone, the allegiance let in as a whole, and the guests by guid (0 the dwelling,
/// 1 its storage too).
/// </summary>
public sealed record HouseRestrictions(bool Open, uint MonarchId, IReadOnlyDictionary<uint, uint> Guests)
{
    /// <summary>The version in front of the list.</summary>
    private const uint Version = 0x10000002;

    public static HouseRestrictions Read(ref PacketReader r)
    {
        r.ReadUInt32(); // version
        bool open = r.ReadUInt32() != 0;
        uint monarch = r.ReadUInt32();
        int count = r.ReadUInt16();
        r.ReadUInt16(); // bucket count
        var guests = new Dictionary<uint, uint>();
        for (int i = 0; i < count; i++)
        {
            uint guest = r.ReadUInt32();
            guests[guest] = r.ReadUInt32();
        }
        return new HouseRestrictions(open, monarch, guests);
    }

    /// <summary>
    /// The HouseUpdateRestrictions event (0x0248): a sequence number, the house, then the list. The
    /// number is one byte, not padded; one of another size is found by the list's version.
    /// </summary>
    public static (uint House, HouseRestrictions Restrictions)? ReadUpdate(ref PacketReader r)
    {
        foreach (int size in (int[])[1, 2, 4])
        {
            var at = r;
            if (at.Remaining < size + 20) return null;
            at.Skip(size);
            uint house = at.ReadUInt32();
            var list = at;
            if (at.ReadUInt32() != Version) continue;
            return (house, Read(ref list));
        }
        return null;
    }

    /// <summary>Whether <paramref name="player"/>, under <paramref name="monarch"/> (0 for none), may enter; a house without an owner is open.</summary>
    public bool Allows(uint owner, uint player, uint monarch) =>
        owner == 0 || Open || owner == player || Guests.ContainsKey(player) || (MonarchId != 0 && MonarchId == monarch);
}

/// <summary>The invisible wall around a private house: where a step into it stops.</summary>
public static class HouseBarrier
{
    /// <summary>A little less than the player's own radius, so walking along the house's outer wall doesn't touch it.</summary>
    public const float Reach = 0.4f;

    private static readonly Vector3[] Around =
        [default, .. Enumerable.Range(0, 8).Select(i => new Vector3(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4), 0) * Reach)];

    /// <summary>
    /// Where a step from <paramref name="from"/> to <paramref name="to"/> may go: all the way, else
    /// along the barrier, else nowhere (a fall goes on). Null when nothing is in the way. Only a part
    /// of the body that comes in from outside is stopped, so someone inside already can still move and leave.
    /// </summary>
    /// <param name="barred">Whether a point is in a house the player may not enter.</param>
    public static Vector3? Stop(Vector3 from, Vector3 to, Func<Vector3, bool> barred)
    {
        if (!Enters(from, to, barred)) return null;
        foreach (var way in (Vector3[])[new(to.X, from.Y, to.Z), new(from.X, to.Y, to.Z), new(from.X, from.Y, to.Z)])
            if (!Enters(from, way, barred)) return way;
        return from;
    }

    private static bool Enters(Vector3 from, Vector3 to, Func<Vector3, bool> barred)
    {
        foreach (var part in Around)
            if (barred(to + part) && !barred(from + part)) return true;
        return false;
    }
}
