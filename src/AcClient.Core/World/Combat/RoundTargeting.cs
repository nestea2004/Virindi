using System.Numerics;
using AcClient.Core.World.Map;

namespace AcClient.Core.World.Combat;

/// <summary>Picks targets for a set of targeting keys: the nearest, the next and the previous.</summary>
public interface ITargetCycler
{
    uint? Nearest(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading);
    uint? Next(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current);
    uint? Previous(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current);
}

/// <summary>
/// The original client's - and = keys: steps through everyone on the radar, all round you, from
/// the nearest outward and back again. The order is kept while you step, though they walk about,
/// so - always goes back to the one = came from. Those who come into range join at the end; it is
/// put in order of distance afresh once you target something another way.
/// </summary>
public sealed class RoundTargeting : ITargetCycler
{
    private readonly Func<WorldObject, uint?, bool> _counts;
    private readonly List<uint> _round = new();
    private uint? _lastPicked;

    public RoundTargeting(Func<WorldObject, uint?, bool> counts) => _counts = (o, self) => counts(o, self) && RadarBlips.IsShown(o);

    public uint? Nearest(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading)
    {
        _round.Clear();
        Refresh(objects, self, from, heading);
        return _lastPicked = _round.Count > 0 ? _round[0] : null;
    }

    public uint? Next(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current) =>
        Step(objects, self, from, heading, current, 1);

    public uint? Previous(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current) =>
        Step(objects, self, from, heading, current, -1);

    private uint? Step(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current, int by)
    {
        int was = _lastPicked is { } last ? _round.IndexOf(last) : -1;
        // Something else was targeted meanwhile: a new round. (The last one gone, say killed, is no reason for one.)
        if (current is not null && current != _lastPicked) { _round.Clear(); was = -1; }
        Refresh(objects, self, from, heading);
        if (_round.Count == 0) return _lastPicked = null;

        int at = current is { } c ? _round.IndexOf(c) : -1;
        int to = at >= 0 ? at + by
            : was >= 0 ? (by > 0 ? was : was - 1) // where the one that went used to be
            : by > 0 ? 0 : _round.Count - 1;
        return _lastPicked = _round[((to % _round.Count) + _round.Count) % _round.Count];
    }

    private void Refresh(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading)
    {
        var inRange = TabTargeting.Candidates(objects, self, from, heading, _counts).Select(c => c.Enemy.Guid).ToList();
        _round.RemoveAll(g => !inRange.Contains(g));
        _round.AddRange(inRange.Where(g => !_round.Contains(g)).ToList());
    }
}
