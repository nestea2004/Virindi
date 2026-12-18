using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.MagTools.Inventory;

/// <summary>What kind of supply a tracked row is (orders the list, as Mag-Tools does).</summary>
public enum SupplyKind { Component, ManaStone, HealingKit, Potion, Ammo, TradeNote, Salvage, Key, Trophy, Other }

/// <summary>The inventory tracker's settings.</summary>
public sealed class InventoryTrackerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Also count potions and elixirs (Mag-Tools tracks comps, mana stones, kits, notes and salvage).</summary>
    public bool TrackPotions { get; set; } = true;
    /// <summary>Also count arrows, bolts, darts and other ammunition.</summary>
    public bool TrackAmmo { get; set; } = true;
    /// <summary>Also count keys.</summary>
    public bool TrackKeys { get; set; } = true;
    /// <summary>More items to count, by name (exact, ignoring case).</summary>
    public List<string> ExtraItems { get; set; } = new();
    /// <summary>Write the carried inventory to the data folder every few minutes (Mag-Tools' inventory logger).</summary>
    public bool LogInventory { get; set; } = true;
}

/// <summary>One counted supply: how many are carried now, and the history for rates.</summary>
public sealed class TrackedSupply(string name, SupplyKind kind, uint icon)
{
    public string Name { get; } = name;
    public SupplyKind Kind { get; } = kind;
    public uint Icon { get; set; } = icon;
    /// <summary>The value of one (pyreals), from the last stack seen.</summary>
    public int UnitValue { get; set; }
    public ValueHistory History { get; } = new();
    public long Count => History.Current;

    /// <summary>Change per hour over the window: negative while being used up.</summary>
    public double? PerHour(DateTime now, TimeSpan window) => History.PerHour(now, window);

    /// <summary>Use per hour (a positive number while being used up), null when not falling.</summary>
    public double? UsePerHour(DateTime now, TimeSpan window) => History.PerHour(now, window) is double r && r < 0 ? -r : null;

    public TimeSpan? TimeLeft(DateTime now, TimeSpan window) => History.TimeLeft(now, window);
}

/// <summary>One line of the profit and loss: the value (pyreals) of a group of carried things.</summary>
public sealed class TrackedValue(string name)
{
    public string Name { get; } = name;
    public ValueHistory History { get; } = new();
    public long Value => History.Current;
    public double? PerHour(DateTime now, TimeSpan window) => History.PerHour(now, window);
}

/// <summary>
/// Counts the supplies the character carries and how fast they go (after Mag-Tools' inventory
/// tracker by Mag-nus): tapers and scarabs, mana stones, healing kits, trade notes, salvage and
/// Dark Isle essences, plus (optionally) potions, ammunition and keys. Also the profit and loss:
/// the value of peas, other components, salvage, and in all (components, salvage, notes and
/// pyreals), per hour, shown in MMDs (250,000 pyreals) as Mag-Tools does.
/// </summary>
public sealed class InventoryTrackerModule : MagToolsFeature<InventoryTrackerSettings>
{
    public const long PyrealsPerMmd = 250_000;
    public static readonly TimeSpan Short = TimeSpan.FromMinutes(5), Long = TimeSpan.FromHours(1);
    public static readonly TimeSpan LogEvery = TimeSpan.FromMinutes(5);

    public override string Name => "InventoryTracker";
    public override bool Enabled => Settings.Enabled;

    private readonly Dictionary<string, TrackedSupply> _supplies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TrackedValue> _values = new();
    private DateTime _nextScan, _nextLog;
    private uint? _player;

    public static readonly string[] ValueNames = ["Peas", "Comps", "Salvage", "Net Profit"];

    public InventoryTrackerModule()
    {
        foreach (var name in ValueNames) _values[name] = new TrackedValue(name);
    }

    /// <summary>The supplies counted so far, in Mag-Tools' order (components first), then by name.</summary>
    public IReadOnlyList<TrackedSupply> Supplies =>
        _supplies.Values.OrderBy(s => s.Kind).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Peas, Comps, Salvage and Net Profit.</summary>
    public IReadOnlyList<TrackedValue> Values => ValueNames.Select(n => _values[n]).ToList();

    /// <summary>When the tracker started counting (this login).</summary>
    public DateTime? Started { get; private set; }

    /// <summary>Forgets every count and starts again (the page's Reset button).</summary>
    public void Reset()
    {
        _supplies.Clear();
        foreach (var name in ValueNames) _values[name] = new TrackedValue(name);
        Started = null;
        _nextScan = default;
    }

    public override void Background(BotContext ctx)
    {
        var host = ctx.Host;
        if (host.PlayerGuid is not { } me) return;
        // Another character: its counts start from nothing.
        if (_player != me) { Reset(); _player = me; }
        if (ctx.Now < _nextScan) return;
        _nextScan = ctx.Now + TimeSpan.FromSeconds(1);
        Scan(ctx.Now, host.LootCarried());
        if (Settings.LogInventory && ctx.Now >= _nextLog)
        {
            _nextLog = ctx.Now + LogEvery;
            InventoryExporter.Log(host);
        }
    }

    /// <summary>Counts what is carried now (public for tests).</summary>
    public void Scan(DateTime now, IEnumerable<WorldObject> carried)
    {
        Started ??= now;
        var counts = new Dictionary<string, (long Count, SupplyKind Kind, uint Icon, int Unit)>(StringComparer.OrdinalIgnoreCase);
        long peas = 0, comps = 0, salvage = 0, net = 0;
        foreach (var o in carried)
        {
            var cls = VTankLootKeys.ObjectClass(o, o.Type);
            int stack = Math.Max(1, o.Details.StackSize ?? 1);
            long value = o.Details.Value ?? 0;

            // Profit and loss: what the carried things are worth.
            if (cls == VTankObjectClass.SpellComponent)
            {
                if (o.Name.Contains("Pea", StringComparison.Ordinal)) peas += value; else comps += value;
                net += value;
            }
            else if (cls == VTankObjectClass.Salvage) { salvage += value; net += value; }
            else if (cls is VTankObjectClass.TradeNote or VTankObjectClass.Money) net += value;

            if (Classify(o, cls) is not { } row) continue;
            var (name, kind) = row;
            counts.TryGetValue(name, out var c);
            counts[name] = (c.Count + stack, kind, c.Icon != 0 ? c.Icon : o.Details.IconId, value > 0 ? (int)(value / stack) : c.Unit);
        }

        foreach (var (name, c) in counts)
        {
            if (!_supplies.TryGetValue(name, out var s)) _supplies[name] = s = new TrackedSupply(name, c.Kind, c.Icon);
            if (c.Unit > 0) s.UnitValue = c.Unit;
            s.History.Record(now, c.Count);
        }
        // Rows no longer carried fall to zero (they stay listed, as in Mag-Tools).
        foreach (var s in _supplies.Values)
            if (!counts.ContainsKey(s.Name)) s.History.Record(now, 0);

        _values["Peas"].History.Record(now, peas);
        _values["Comps"].History.Record(now, comps);
        _values["Salvage"].History.Record(now, salvage);
        _values["Net Profit"].History.Record(now, net);
    }

    /// <summary>The row an item counts toward, or null when it isn't tracked.</summary>
    public (string Name, SupplyKind Kind)? Classify(WorldObject o, VTankObjectClass cls)
    {
        string name = o.Name;
        if (Settings.ExtraItems.Contains(name, StringComparer.OrdinalIgnoreCase)) return (name, SupplyKind.Other);
        switch (cls)
        {
            case VTankObjectClass.SpellComponent when name.Contains("Taper") || name.Contains("Scarab"):
                return (name, SupplyKind.Component);
            case VTankObjectClass.ManaStone: return (name, SupplyKind.ManaStone);
            case VTankObjectClass.HealingKit: return (name, SupplyKind.HealingKit);
            case VTankObjectClass.TradeNote: return ("Trade Note", SupplyKind.TradeNote);
            case VTankObjectClass.Salvage: return ("Salvage", SupplyKind.Salvage);
            case VTankObjectClass.Key when Settings.TrackKeys: return (name, SupplyKind.Key);
        }
        if (name is "Corrupted Essence" or "Lesser Corrupted Essence") return ("Corrupted Essence", SupplyKind.Trophy);
        if (Settings.TrackAmmo && IsAmmo(o)) return (name, SupplyKind.Ammo);
        if (Settings.TrackPotions && IsPotion(o, cls)) return (name, SupplyKind.Potion);
        return null;
    }

    public static bool IsAmmo(WorldObject o) =>
        ((o.Details.ValidLocations | o.Details.CurrentWieldedLocation) & EquipMask.MissileAmmo) != 0;

    private static readonly string[] PotionWords = ["Potion", "Elixir", "Draught", "Tonic", "Philtre", "Brew"];

    public static bool IsPotion(WorldObject o, VTankObjectClass cls) =>
        cls is VTankObjectClass.Food or VTankObjectClass.CraftedAlchemy or VTankObjectClass.Misc
        && PotionWords.Any(w => o.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>"12.3" MMDs from pyreals, as the profit column shows.</summary>
    public static string Mmd(double pyreals) => (pyreals / PyrealsPerMmd).ToString("N1", System.Globalization.CultureInfo.InvariantCulture);
}
