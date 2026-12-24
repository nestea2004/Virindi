using System.Diagnostics;
using AcClient.Core.Net;

namespace AcClient.Core.World.Combat;

/// <summary>
/// One spell in effect on the player, as the server sends it. <see cref="StartTime"/> is ACE's
/// relative clock: 0 when cast, counting down as seconds pass, so time left is
/// <c>Duration + StartTime</c>. A <see cref="Duration"/> of -1 lasts until the item that grants it
/// is taken off.
/// </summary>
public sealed record Enchantment(
    ushort SpellId,
    ushort Layer,
    ushort Category,
    uint Power,
    double StartTime,
    double Duration,
    uint Caster,
    uint StatModType,
    uint StatModKey,
    float StatModValue,
    uint SpellSet)
{
    public const ushort VitaeSpell = 666;
    public const uint BeneficialFlag = 0x02000000;
    private const ushort CooldownBit = 0x8000;

    public bool IsVitae => SpellId == VitaeSpell;
    public bool IsCooldown => (SpellId & CooldownBit) != 0;
    public bool IsPermanent => Duration < 0;

    /// <summary>An item spell: lasts while the item is worn. Vitae also has no timer but is not one.</summary>
    public bool IsItemSpell => IsPermanent && !IsVitae;

    /// <summary>Vitae's penalty in whole percent (a stat mod of 0.95 is 5); 0 for any other spell.</summary>
    public int VitaePenaltyPercent => IsVitae ? (int)Math.Round((1 - StatModValue) * 100) : 0;

    /// <summary>The server marks a beneficial spell in the stat mod type; vitae is never one.</summary>
    public bool IsBeneficial => !IsVitae && (StatModType & BeneficialFlag) != 0;

    /// <summary>Seconds left when the server sent it (infinite when permanent).</summary>
    public double RemainingWhenSent => IsPermanent || IsVitae ? double.PositiveInfinity : Math.Max(0, Duration + StartTime);

    /// <summary>spell, layer, category, has-set (ushorts), power, start, duration, caster, degrade x2, last degraded, stat mod type/key/value [, set id].</summary>
    public static Enchantment Read(ref PacketReader r)
    {
        ushort spell = r.ReadUInt16();
        ushort layer = r.ReadUInt16();
        ushort category = r.ReadUInt16();
        bool hasSet = r.ReadUInt16() != 0;
        uint power = r.ReadUInt32();
        double start = r.ReadDouble();
        double duration = r.ReadDouble();
        uint caster = r.ReadUInt32();
        r.ReadSingle(); r.ReadSingle(); // degrade modifier, limit
        r.ReadDouble();                 // last degraded
        uint type = r.ReadUInt32();
        uint key = r.ReadUInt32();
        float value = r.ReadSingle();
        uint set = hasSet ? r.ReadUInt32() : 0;
        return new Enchantment(spell, layer, category, power, start, duration, caster, type, key, value, set);
    }

    public static List<Enchantment> ReadList(ref PacketReader r)
    {
        int count = r.ReadInt32();
        var list = new List<Enchantment>(Math.Max(0, Math.Min(count, 512)));
        for (int i = 0; i < count; i++) list.Add(Read(ref r));
        return list;
    }

    /// <summary>The enchantment registry of a PlayerDescription: a mask, then multiplicative, additive and cooldown lists, then a single vitae.</summary>
    public static List<Enchantment> ReadRegistry(ref PacketReader r)
    {
        uint mask = r.ReadUInt32();
        var all = new List<Enchantment>();
        if ((mask & 0x1) != 0) all.AddRange(ReadList(ref r));
        if ((mask & 0x2) != 0) all.AddRange(ReadList(ref r));
        if ((mask & 0x8) != 0) all.AddRange(ReadList(ref r));
        if ((mask & 0x4) != 0) all.Add(Read(ref r));
        return all;
    }
}

/// <summary>An enchantment and how long it has left right now.</summary>
public sealed record ActiveEnchantment(Enchantment Spell, double Remaining, long Order);

/// <summary>
/// The spells in effect on the player, kept from the PlayerDescription and the Magic* events.
/// Written on the network thread, read anywhere: every accessor takes a lock.
/// </summary>
public sealed class EnchantmentRegistry
{
    public const uint UpdateEvent = 0x02C2, RemoveEvent = 0x02C3, UpdateManyEvent = 0x02C4, RemoveManyEvent = 0x02C5,
        PurgeEvent = 0x02C6, DispelEvent = 0x02C7, DispelManyEvent = 0x02C8, PurgeBadEvent = 0x0312;

    private sealed record Entry(Enchantment Spell, double ReceivedAt, long Order);

    private readonly object _lock = new();
    private readonly Dictionary<(ushort, ushort), Entry> _entries = new();
    private readonly Func<double> _clock;
    private long _order;

    public EnchantmentRegistry(Func<double>? clock = null)
    {
        var watch = Stopwatch.StartNew();
        _clock = clock ?? (() => watch.Elapsed.TotalSeconds);
    }

    /// <summary>Bumped on every change, so a UI can rebuild only when something changed.</summary>
    public int Version { get; private set; }

    public int Count { get { lock (_lock) return _entries.Count; } }

    public void Reset(IEnumerable<Enchantment> all)
    {
        lock (_lock)
        {
            _entries.Clear();
            foreach (var e in all) Put(e);
            Version++;
        }
    }

    public void Update(Enchantment e)
    {
        lock (_lock) { Put(e); Version++; }
    }

    public bool Remove(ushort spell, ushort layer)
    {
        lock (_lock)
        {
            if (!_entries.Remove((spell, layer))) return false;
            Version++;
            return true;
        }
    }

    /// <summary>Drops everything that wears off (not item spells), or only the harmful ones.</summary>
    public void Purge(bool badOnly)
    {
        lock (_lock)
        {
            foreach (var key in _entries.Where(p => !p.Value.Spell.IsPermanent && !p.Value.Spell.IsVitae && (!badOnly || !p.Value.Spell.IsBeneficial)).Select(p => p.Key).ToList())
                _entries.Remove(key);
            Version++;
        }
    }

    /// <summary>Everything in effect with its time left, oldest first; expired timed spells are left out.</summary>
    public IReadOnlyList<ActiveEnchantment> Snapshot()
    {
        double now = _clock();
        lock (_lock)
        {
            return _entries.Values
                .Select(e => new ActiveEnchantment(e.Spell, double.IsInfinity(e.Spell.RemainingWhenSent) ? double.PositiveInfinity : e.Spell.RemainingWhenSent - (now - e.ReceivedAt), e.Order))
                .Where(a => a.Remaining > 0)
                .OrderBy(a => a.Order)
                .ToList();
        }
    }

    /// <summary>Handles a Magic* enchantment event; false when <paramref name="type"/> is not one.</summary>
    public bool TryHandle(uint type, ref PacketReader r)
    {
        switch (type)
        {
            case UpdateEvent: Update(Enchantment.Read(ref r)); return true;
            case UpdateManyEvent:
                lock (_lock) { foreach (var e in Enchantment.ReadList(ref r)) Put(e); Version++; }
                return true;
            case RemoveEvent:
            case DispelEvent:
                Remove(r.ReadUInt16(), r.ReadUInt16());
                return true;
            case RemoveManyEvent:
            case DispelManyEvent:
            {
                int count = r.ReadInt32();
                lock (_lock)
                {
                    for (int i = 0; i < count; i++) _entries.Remove((r.ReadUInt16(), r.ReadUInt16()));
                    Version++;
                }
                return true;
            }
            case PurgeEvent: Purge(badOnly: false); return true;
            case PurgeBadEvent: Purge(badOnly: true); return true;
            default: return false;
        }
    }

    private void Put(Enchantment e)
    {
        // Vitae is always layer 0 and replaces itself; a recast keeps its place in the order.
        long order = _entries.TryGetValue((e.SpellId, e.Layer), out var old) ? old.Order : ++_order;
        _entries[(e.SpellId, e.Layer)] = new Entry(e, _clock(), order);
    }
}

/// <summary>Groups enchantments the way a buff bar shows them: one icon per spell category, the strongest winning.</summary>
public static class BuffList
{
    /// <summary>One icon: the spell in force and any weaker ones of the same kind it surpasses.</summary>
    public sealed record Buff(ActiveEnchantment Top, IReadOnlyList<ActiveEnchantment> Surpassed)
    {
        public Enchantment Spell => Top.Spell;
    }

    /// <summary>Seconds left below which an icon blinks to warn that it is about to wear off.</summary>
    public const double ExpiringSeconds = 15;

    /// <summary>True when a timed spell is in its last <see cref="ExpiringSeconds"/>.</summary>
    public static bool IsExpiring(double remaining) => !double.IsInfinity(remaining) && remaining < ExpiringSeconds;

    /// <summary>
    /// What the bar shows: everything, or (when <paramref name="showItemSpells"/> is false) without
    /// the spells worn items cast. Vitae is never hidden: it has no timer, but it is no item spell.
    /// </summary>
    public static IEnumerable<ActiveEnchantment> Visible(IEnumerable<ActiveEnchantment> all, bool showItemSpells) =>
        showItemSpells ? all : all.Where(a => !a.Spell.IsItemSpell);

    /// <summary>
    /// Buffs and debuffs (vitae first among debuffs), cooldowns left out, in the order first cast.
    /// <paramref name="beneficial"/> says from the spell table whether a spell is a buff (null when
    /// it isn't known there): servers don't always set the beneficial bit in the stat mod type, and
    /// the retail client goes by the spell table too. Without it, the stat mod type decides.
    /// </summary>
    public static (IReadOnlyList<Buff> Buffs, IReadOnlyList<Buff> Debuffs) Group(IEnumerable<ActiveEnchantment> all, Func<ushort, bool?>? beneficial = null)
    {
        bool Good(Enchantment e) => !e.IsVitae && (beneficial?.Invoke(e.SpellId) ?? e.IsBeneficial);
        var groups = all
            .Where(a => !a.Spell.IsCooldown)
            .GroupBy(a => (Good(a.Spell), a.Spell.Category == 0 ? (uint)a.Spell.SpellId << 16 : a.Spell.Category))
            .Select(g =>
            {
                var ranked = g.OrderByDescending(a => a.Spell.Power).ThenByDescending(a => a.Order).ToList();
                return new Buff(ranked[0], ranked.Skip(1).ToList());
            })
            .ToList();
        var buffs = groups.Where(b => Good(b.Spell))
            .OrderBy(b => b.Spell.IsPermanent).ThenBy(b => b.Top.Order).ToList();
        var debuffs = groups.Where(b => !Good(b.Spell))
            .OrderByDescending(b => b.Spell.IsVitae).ThenBy(b => b.Top.Order).ToList(); // vitae first: the death penalty in plain sight
        return (buffs, debuffs);
    }

    /// <summary>
    /// The collapsed form of a buff bar section: at most <paramref name="slots"/> icons, the last
    /// of them a "+N" that stands for the rest. Item spells fold first (two or more of them fold
    /// even when everything would fit); of the others, vitae always stays, then the ones that run out
    /// soonest. Both lists keep the original order. Folded is empty when nothing folds.
    /// </summary>
    public static (IReadOnlyList<Buff> Shown, IReadOnlyList<Buff> Folded) Fold(IReadOnlyList<Buff> list, int slots)
    {
        slots = Math.Max(1, slots);
        int items = list.Count(b => b.Spell.IsItemSpell);
        if (list.Count <= slots && items < 2) return (list, Array.Empty<Buff>());
        var keep = Enumerable.Range(0, list.Count)
            .Where(i => !list[i].Spell.IsItemSpell)
            .OrderBy(i => list[i].Spell.IsVitae ? 0 : 1).ThenBy(i => list[i].Top.Remaining).ThenBy(i => i)
            .Take(slots - 1)
            .ToHashSet();
        var shown = new List<Buff>();
        var folded = new List<Buff>();
        for (int i = 0; i < list.Count; i++) (keep.Contains(i) ? shown : folded).Add(list[i]);
        return (shown, folded);
    }

    /// <summary>WoW-style short time under an icon: "45s", "12m", "2h"; empty when it never wears off.</summary>
    public static string ShortTime(double seconds)
    {
        if (double.IsInfinity(seconds)) return "";
        if (seconds < 60) return $"{Math.Ceiling(seconds):0}s";
        if (seconds < 3600) return $"{Math.Ceiling(seconds / 60):0}m";
        return $"{Math.Ceiling(seconds / 3600):0}h";
    }

    /// <summary>The tooltip's time line: "12 minutes remaining", "45 seconds remaining".</summary>
    public static string LongTime(double seconds)
    {
        if (double.IsInfinity(seconds)) return "Lasts while the item is worn";
        if (seconds < 60) { int s = (int)Math.Ceiling(seconds); return $"{s} second{(s == 1 ? "" : "s")} remaining"; }
        if (seconds < 3600) { int m = (int)Math.Ceiling(seconds / 60); return $"{m} minute{(m == 1 ? "" : "s")} remaining"; }
        int h = (int)(seconds / 3600), rest = (int)Math.Ceiling((seconds - h * 3600) / 60);
        return rest == 0 ? $"{h} hour{(h == 1 ? "" : "s")} remaining" : $"{h} hour{(h == 1 ? "" : "s")} {rest} min remaining";
    }
}
