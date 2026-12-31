using AcClient.Core.Dat.Spells;

namespace AcClient.Core.World.Combat;

/// <summary>
/// The spell built into a wielded wand, staff or orb. The item casts it with its own mana and
/// spellcraft, so the character need not know it. The server casts it when the item is used on a target.
/// </summary>
public static class CasterSpell
{
    /// <summary>The selection value for the wielded caster's own spell; bar spells are 0 and up, -1 is none.</summary>
    public const int Index = -2;

    /// <summary>The caster <paramref name="player"/> wields, or null.</summary>
    public static WorldObject? Wielded(IEnumerable<WorldObject> objects, uint player) =>
        objects.FirstOrDefault(o => o.WielderId == player && (o.Type & ItemType.Caster) != 0);

    /// <summary>
    /// What to use the caster on: the player for self and untargeted spells (the server has no
    /// untargeted form of this), else the current target, or the player for a beneficial spell with
    /// nothing targeted. Null when a target must be picked first.
    /// </summary>
    public static uint? Target(SpellInfo? spell, uint player, uint? current) =>
        spell is { IsSelf: true } or { IsUntargeted: true } ? player : current ?? (spell is { IsBeneficial: true } ? player : null);

    /// <summary>
    /// The selection after one step along the bar, the caster's spell standing before the first
    /// spell. It wraps round; from nothing selected, a step forward takes <paramref name="first"/>
    /// (the first spell in view) and one back the last spell.
    /// </summary>
    public static int Step(int current, int step, int count, bool hasCasterSpell, int first)
    {
        if (count == 0) return hasCasterSpell ? Index : -1;
        if (current == -1 || (current == Index && !hasCasterSpell)) return step > 0 ? Math.Min(first, count - 1) : count - 1;
        int lead = hasCasterSpell ? 1 : 0, total = count + lead;
        int place = current == Index ? 0 : current + lead;
        int next = ((place + step) % total + total) % total;
        return next < lead ? Index : next - lead;
    }
}
