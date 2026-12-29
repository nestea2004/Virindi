using System.Text.Json;
using AcClient.Core.Dat.Spells;

namespace AcClient.Core.World.Combat;

/// <summary>
/// The eight spell bars saved under a name, to load on any character of any realm: the game itself
/// keeps the bars on each character.
/// </summary>
public sealed record SpellBarSet(string Name, IReadOnlyList<IReadOnlyList<uint>> Bars)
{
    public int Count => Bars.Sum(b => b.Count);

    /// <summary>The bars as they are now.</summary>
    public static SpellBarSet Of(string name, Spellbook book) =>
        new(name, Enumerable.Range(0, Spellbook.BarCount).Select(book.Bar).ToArray());

    private sealed record Saved(string? Name, uint[]?[]? Bars);

    public string ToJson() => JsonSerializer.Serialize(new Saved(Name, Bars.Select(b => (uint[]?)b.ToArray()).ToArray()));

    /// <summary>Reads a saved set; null if the text isn't one.</summary>
    public static SpellBarSet? FromJson(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize<Saved>(json) is not { Bars: { } bars } saved) return null;
            return new SpellBarSet(saved.Name ?? "", Enumerable.Range(0, Spellbook.BarCount)
                .Select(i => (IReadOnlyList<uint>)(i < bars.Length ? bars[i] ?? [] : [])).ToArray());
        }
        catch (JsonException) { return null; }
    }

    /// <summary><paramref name="name"/> as a file name (no extension); empty when nothing usable is left.</summary>
    public static string FileName(string name) =>
        string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
}

/// <summary>One change to a spell bar: put the spell at the position, or (null) take it off.</summary>
public readonly record struct SpellBarStep(int Bar, uint SpellId, int? Position);

/// <summary>What loading a <see cref="SpellBarSet"/> does on this character.</summary>
/// <param name="Steps">The changes, in order; empty when the bars already match.</param>
/// <param name="Swapped">Spells not known here, replaced by another level of the same spell.</param>
/// <param name="Missing">Spells left off: neither they nor another level of them is known here.</param>
public sealed record SpellBarPlan(IReadOnlyList<SpellBarStep> Steps, IReadOnlyList<(uint Wanted, uint Used)> Swapped, IReadOnlyList<uint> Missing)
{
    public static SpellBarPlan For(SpellBarSet set, Spellbook book, IReadOnlyDictionary<uint, SpellInfo>? table)
    {
        var steps = new List<SpellBarStep>();
        var swapped = new List<(uint, uint)>();
        var missing = new List<uint>();
        var known = book.Known.ToHashSet();
        var knownInfo = table is null ? [] : known.Select(id => table.GetValueOrDefault(id)).OfType<SpellInfo>().ToList();
        for (int bar = 0; bar < Spellbook.BarCount; bar++)
        {
            var saved = bar < set.Bars.Count ? set.Bars[bar] : [];
            var own = saved.Where(known.Contains).ToHashSet();
            var wanted = new List<uint>();
            foreach (uint id in saved.Distinct())
            {
                uint use = id;
                if (!known.Contains(id))
                {
                    if (table?.GetValueOrDefault(id) is not { } spell || BestLevel(spell, knownInfo) is not { } best)
                    {
                        missing.Add(id);
                        continue;
                    }
                    use = best.Id;
                    // The bar holds each spell once: another place on it already has this one.
                    if (own.Contains(use) || wanted.Contains(use)) continue;
                    swapped.Add((id, use));
                }
                wanted.Add(use);
            }

            // What already stands right at the start of the bar stays; the rest is taken off and put on in order.
            var now = book.Bar(bar);
            int same = 0;
            while (same < now.Count && same < wanted.Count && now[same] == wanted[same]) same++;
            for (int i = now.Count - 1; i >= same; i--) steps.Add(new SpellBarStep(bar, now[i], null));
            for (int i = same; i < wanted.Count; i++) steps.Add(new SpellBarStep(bar, wanted[i], i));
        }
        return new SpellBarPlan(steps, swapped, missing.Distinct().ToList());
    }

    /// <summary>The highest known level of the same spell, or null.</summary>
    private static SpellInfo? BestLevel(SpellInfo spell, IEnumerable<SpellInfo> known) => known
        .Where(s => IsSameSpell(spell, s))
        .MaxBy(s => (s.Level, s.Power));

    /// <summary>True for two levels of one spell: same category, kind of target and direction. Recalls and portals are each their own.</summary>
    public static bool IsSameSpell(SpellInfo a, SpellInfo b)
    {
        const SpellFlags kind = SpellFlags.Beneficial | SpellFlags.SelfTargeted | SpellFlags.NonTrackingProjectile | SpellFlags.FellowshipSpell;
        return a.Category != 0 && a.Category == b.Category && a.School == b.School && a.Type == b.Type && a.TargetMask == b.TargetMask && a.IconId == b.IconId
            && (a.Flags & kind) == (b.Flags & kind)
            && a.Type is not (SpellType.PortalLink or SpellType.PortalRecall or SpellType.PortalSummon or SpellType.PortalSending or SpellType.FellowPortalSending);
    }
}
