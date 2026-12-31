using AcClient.Core.Automation.MagTools.Combat;
using AcClient.Core.Messages;

namespace AcClient.Core.World.Combat;

/// <summary>
/// What the "select previous selection" and "select last attacker" keys go back to: the thing
/// selected before the one now, and whoever last struck, missed or cast on you. The server names
/// attackers but doesn't say which one of several it was, so the nearest of that name counts.
/// </summary>
public sealed class SelectionMemory
{
    private readonly CombatReader _reader = new();
    private uint? _current;

    /// <summary>The thing selected before the last one (so the key goes back and forth between two).</summary>
    public uint? Previous { get; private set; }

    /// <summary>The name of the last one to attack you.</summary>
    public string? LastAttacker { get; private set; }

    /// <summary>Notes a new selection (null: nothing selected, so the last thing becomes the previous one).</summary>
    public void Selected(uint? guid)
    {
        if (guid == _current) return;
        if (_current is { } was) Previous = was;
        _current = guid;
    }

    public void Note(CombatNotice notice)
    {
        if (notice.Kind is CombatNoticeKind.YouWereHit or CombatNoticeKind.YouEvaded) LastAttacker = notice.Name;
    }

    /// <summary>Spells only show as chat lines ("... scorches you for 47 points with Flame Arc VII.").</summary>
    public void Note(ChatLine line)
    {
        if (_reader.Read(line, DateTime.UtcNow) is { Outgoing: false, Other.Length: > 0 } hit) LastAttacker = hit.Other;
    }

    /// <summary>The last attacker, if someone of that name is still about: the nearest one to <paramref name="from"/>.</summary>
    public uint? FindLastAttacker(IEnumerable<WorldObject> objects, uint? self, System.Numerics.Vector3 from)
    {
        if (LastAttacker is not { } name) return null;
        return objects
            .Where(o => o.Guid != self && o.IsCreature && o.IsInWorld && o.Position is not null && o.Name == name)
            .MinBy(o => (o.Position!.Value.Global - from).LengthSquared())?.Guid;
    }
}
