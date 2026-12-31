using System.Numerics;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.World.Combat;

/// <summary>
/// WoW-style enemy targeting. <see cref="Nearest"/> (Backspace) picks the closest enemy in range
/// wherever it is. <see cref="Next"/> (Tab) cycles: enemies in front of you first, nearest first,
/// visiting each one before coming back round, so a pack whose members shuffle about is still
/// stepped through in full; with nothing in front it falls back to enemies anywhere in range.
/// <see cref="Previous"/> (Shift+Tab) walks back through what Tab picked.
/// Positions are AC global coordinates (X east, Y north, metres); headings 0 = north, clockwise.
/// </summary>
public sealed class TabTargeting : ITargetCycler
{
    /// <summary>
    /// How far away an enemy can be targeted. AC fights start farther out than WoW's 40 yards
    /// (archers and casters pull from well past it), so this reaches about as far as the server
    /// shows monsters on the radar.
    /// </summary>
    public const float Range = 100f;

    /// <summary>Half the width of the "in front" cone, in radians (150 degrees across).</summary>
    public const float FrontHalfAngle = 75f * MathF.PI / 180f;

    private readonly List<uint> _visited = new();
    private uint? _lastPicked;
    private readonly Func<WorldObject, uint?, bool> _counts;

    /// <param name="counts">What this cycler targets (default: enemies); see <see cref="TargetGroups"/>.</param>
    public TabTargeting(Func<WorldObject, uint?, bool>? counts = null) => _counts = counts ?? IsEnemy;

    /// <summary>An enemy you can target: a creature the server marks attackable, not a player, in the world.</summary>
    public static bool IsEnemy(WorldObject o, uint? self) =>
        o.Guid != self && o.IsCreature && !o.IsPlayer && o.IsInWorld
        && (o.DescriptionFlags & ObjectDescriptionFlags.Attackable) != 0;

    /// <summary>
    /// The enemy the "Auto Target" option turns to: the closest one still alive that you can see.
    /// Someone's pet never counts. <paramref name="inSight"/> is asked nearest first, only as far as needed.
    /// </summary>
    public static uint? Closest(IEnumerable<WorldObject> objects, uint? self, Vector3 from, Func<uint, bool> isDead, Func<WorldObject, bool> inSight) =>
        Candidates(objects, self, from, 0, (o, me) => IsEnemy(o, me) && o.Details.PetOwner == 0 && !isDead(o.Guid))
            .Select(c => c.Enemy).FirstOrDefault(inSight)?.Guid;

    /// <summary>The enemies in range, nearest first, with whether each is in front.</summary>
    public static List<(WorldObject Enemy, float Distance, bool InFront)> Candidates(
        IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, Func<WorldObject, uint?, bool>? counts = null)
    {
        counts ??= IsEnemy;
        var list = new List<(WorldObject, float, bool)>();
        foreach (var o in objects)
        {
            if (!counts(o, self) || o.Position is not { } p) continue;
            var d = p.Global - from;
            float flat = MathF.Sqrt(d.X * d.X + d.Y * d.Y);
            float distance = MathF.Sqrt(flat * flat + d.Z * d.Z);
            if (distance > Range) continue;
            bool front = flat < 1.5f || MathF.Abs(AngleBetween(MathF.Atan2(d.X, d.Y), heading)) <= FrontHalfAngle;
            list.Add((o, distance, front));
        }
        list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return list;
    }

    /// <summary>The closest enemy in range, in front or not; null when there is none.</summary>
    public uint? Nearest(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading)
    {
        var all = Candidates(objects, self, from, heading, _counts);
        if (all.Count == 0) return null;
        uint pick = all[0].Enemy.Guid;
        Remember(pick, restart: true);
        return pick;
    }

    /// <summary>
    /// The next enemy for Tab: the nearest one in front not yet visited this round (or anywhere
    /// in range when nothing is in front). <paramref name="current"/> is today's target: if it was
    /// picked some other way (a click), the round starts over from it.
    /// </summary>
    public uint? Next(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current)
    {
        var all = Candidates(objects, self, from, heading, _counts);
        var pool = all.Where(c => c.InFront).Select(c => c.Enemy.Guid).ToList();
        if (pool.Count == 0) pool = all.Select(c => c.Enemy.Guid).ToList();
        if (pool.Count == 0) return null;

        if (current != _lastPicked) { _visited.Clear(); if (current is { } c) _visited.Add(c); }
        _visited.RemoveAll(g => !pool.Contains(g) && g != current); // gone or out of reach

        var fresh = pool.Where(g => g != current && !_visited.Contains(g)).ToList();
        uint pick;
        if (fresh.Count > 0) pick = fresh[0];
        else
        {
            // Everyone has had a turn: start a new round with the nearest that isn't the current target.
            pick = pool.FirstOrDefault(g => g != current, pool[0]);
            _visited.Clear();
            if (current is { } c) _visited.Add(c);
        }
        Remember(pick, restart: false);
        return pick;
    }

    /// <summary>Shift+Tab: the enemy Tab picked before the current one, if it is still in range.</summary>
    public uint? Previous(IEnumerable<WorldObject> objects, uint? self, Vector3 from, float heading, uint? current)
    {
        var inRange = Candidates(objects, self, from, heading, _counts).Select(c => c.Enemy.Guid).ToHashSet();
        int at = current is { } c ? _visited.LastIndexOf(c) : -1;
        for (int i = (at < 0 ? _visited.Count : at) - 1; i >= 0; i--)
        {
            if (!inRange.Contains(_visited[i])) continue;
            uint pick = _visited[i];
            _lastPicked = pick;
            return pick;
        }
        return Next(objects, self, from, heading, current);
    }

    private void Remember(uint pick, bool restart)
    {
        if (restart) _visited.Clear();
        _visited.Remove(pick);
        _visited.Add(pick);
        _lastPicked = pick;
    }

    private static float AngleBetween(float a, float b)
    {
        float d = (a - b) % (2 * MathF.PI);
        if (d > MathF.PI) d -= 2 * MathF.PI;
        if (d < -MathF.PI) d += 2 * MathF.PI;
        return d;
    }
}

/// <summary>
/// What each targeting key cycles through, as the original client's selection keys do: enemies,
/// other players, NPCs (vendors and other creatures you can't attack), items lying about that can
/// be picked up, and corpses.
/// </summary>
public static class TargetGroups
{
    public static bool Enemy(WorldObject o, uint? self) => TabTargeting.IsEnemy(o, self);

    public static bool Player(WorldObject o, uint? self) =>
        o.Guid != self && o.IsInWorld && Interactions.Classify(o) == InteractionKind.Player;

    public static bool Npc(WorldObject o, uint? self) =>
        o.Guid != self && o.IsInWorld && Interactions.Classify(o) is InteractionKind.Npc or InteractionKind.Vendor;

    /// <summary>Everyone the - and = keys step through: enemies, NPCs and vendors.</summary>
    public static bool NpcOrEnemy(WorldObject o, uint? self) => Enemy(o, self) || Npc(o, self);

    /// <summary>Loose items: not stuck in place (signs, statues and other fixtures are).</summary>
    public static bool Item(WorldObject o, uint? self) =>
        o.Guid != self && o.IsInWorld && (o.DescriptionFlags & ObjectDescriptionFlags.Stuck) == 0
        && Interactions.Classify(o) == InteractionKind.Item;

    public static bool Corpse(WorldObject o, uint? self) =>
        o.IsInWorld && Interactions.Classify(o) == InteractionKind.Corpse;
}
