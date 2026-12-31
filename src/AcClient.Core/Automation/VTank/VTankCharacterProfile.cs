using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.VTank;

/// <summary>A VTank .usd is a count followed by named tables, each encoded like the table in a .met.</summary>
public sealed class VTankCharacterProfile
{
    private readonly Dictionary<string, MetaValue> _settings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _kits = [];
    private readonly Dictionary<int, List<string>> _supplies = [];
    private readonly Dictionary<uint, List<uint>> _itemSpells = [];
    private readonly List<uint> _extra = [], _excluded = [];
    private readonly Dictionary<string, uint> _gems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _skippedTables = [];
    private MetaTable? _monsters;

    public sealed record Result(int Settings, int Monsters, int Kits, IReadOnlyList<string> Skipped)
    {
        public string Summary => $"Applied {Settings} settings, {Monsters} monster rules and {Kits} kit names. " +
            (Skipped.Count == 0 ? "" : $"Skipped {Skipped.Count} unsupported or invalid entries (see log).");
    }

    public static VTankCharacterProfile Load(string path)
    {
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new FormatException("The .usd exceeds 8 MiB.");
        return Parse(File.ReadAllBytes(path));
    }

    public static VTankCharacterProfile Parse(byte[] bytes)
    {
        var r = new MetaReader(bytes);
        if (!int.TryParse(r.Line(), out int count) || count is < 1 or > 128)
            throw new FormatException("Invalid .usd table count.");
        var profile = new VTankCharacterProfile();
        var names = profile._present;
        for (int i = 0; i < count; i++)
        {
            string name = r.Line();
            if (!names.Add(name)) throw new FormatException($"Duplicate .usd table: {name}");
            var t = r.ReadTable();
            switch (name)
            {
                case "Settings":
                    int key = t.Column("Setting"), value = t.Column("Value");
                    if (key < 0 || value < 0) throw new FormatException("Missing Setting or Value column.");
                    foreach (var row in t.Rows) profile._settings[row[key].Text] = row[value];
                    break;
                case "MyMonsters":
                    if (!t.Has("MonsterName") || !t.Has("AttackPriority") || !t.Has("Attack"))
                        throw new FormatException("Invalid MyMonsters columns.");
                    // The UI stops the macro after loading. Validate every row before that point.
                    for (int row = 0; row < t.Rows.Count; row++) Monster(t, row);
                    profile._monsters = t;
                    break;
                case "AssistItems" when t.Has("Object") && t.Has("Type"):
                    foreach (var row in t.Rows)
                    {
                        var item = row[t.Column("Object")];
                        if (item.Kind == MetaValueKind.String && item.Text.Trim() != "" &&
                            int.TryParse(row[t.Column("Type")].Text, out int type) && type is 0 or 1 or 2 or 3 or 6 or 8)
                        {
                            if (type == 0) profile._kits.Add(item.Text.Trim());
                            else
                            {
                                if (!profile._supplies.TryGetValue(type, out var list)) profile._supplies[type] = list = [];
                                list.Add(item.Text.Trim());
                            }
                        }
                        else if (!profile._skippedTables.Contains(name)) profile._skippedTables.Add(name);
                    }
                    break;
                case "ExtraBuffSpells" or "AntiExtraBuffSpells" when t.Has("ExemplarId"):
                    var ids = name == "ExtraBuffSpells" ? profile._extra : profile._excluded;
                    foreach (var row in t.Rows)
                        if (row[t.Column("ExemplarId")].Int is > 0 and var exemplar) ids.Add((uint)exemplar);
                    break;
                case "BuffedItems" when t.Has("Object") && t.Has("Spell"):
                    foreach (var row in t.Rows)
                    {
                        uint guid = unchecked((uint)row[t.Column("Object")].Int);
                        int id = row[t.Column("Spell")].Int;
                        if (guid == 0 || id <= 0) continue;
                        if (!profile._itemSpells.TryGetValue(guid, out var idsForItem))
                            profile._itemSpells[guid] = idsForItem = [];
                        idsForItem.Add((uint)id);
                    }
                    break;
                case "GemFoodItems" when t.Has("Name") && t.Has("Spell"):
                    foreach (var row in t.Rows)
                        if (row[t.Column("Spell")].Int is > 0 and var sid)
                            profile._gems[row[t.Column("Name")].Text.Trim()] = (uint)sid;
                    break;
                default:
                    if (t.Rows.Count > 0) profile._skippedTables.Add(name);
                    break;
            }
        }
        if (!r.AtEnd || !names.Contains("Settings")) throw new FormatException("Incomplete or trailing .usd data.");
        return profile;
    }

    // eDamageElement values in uTank2 differ from both LifeTank's enum and the AC damage bitmask.
    private static DamageElement? Element(int id) => id switch
    {
        0 => DamageElement.Piercing, 1 => DamageElement.Bludgeoning, 2 => DamageElement.Slashing,
        3 => DamageElement.Acid, 4 => DamageElement.Lightning, 5 => DamageElement.Cold,
        6 => DamageElement.Fire, 9 => DamageElement.Nether, _ => null
    };

    private static MonsterEntry Monster(MetaTable t, int row)
    {
        MetaValue? Cell(string key) => t.Get(row, key);
        uint Equipment(string key)
        {
            uint guid = unchecked((uint)(Cell(key)?.Int ?? 0));
            return guid is >= 0x80000000 and <= 0xFFFFFF00 ? guid : 0;
        }
        bool? Flag(string key) => Cell(key) is { } v ? MetaOptions.ParseBool(v.Text) : null;
        string name = Cell("MonsterName")!.Text.Trim();
        if (name.Length == 0 || !int.TryParse(Cell("AttackPriority")!.Text, out int priority) || Flag("Attack") is not bool attack)
            throw new FormatException($"Malformed monster rule {row + 1}.");
        var damage = Element(Cell("DamageType")?.Int ?? 8);
        bool? ring = Flag("Ring"), streak = Flag("Streak");
        bool skip = priority < 0 || (!attack && ring != true && streak != true);
        return new MonsterEntry
        {
            PrimaryGuid = Equipment("WeaponToUse"), SecondaryGuid = Equipment("SecondaryEquip"),
            Name = name, Priority = Math.Clamp(priority, 0, 100), PriorityByHand = true, Enabled = !skip, NeverAttack = skip,
            UseDefaultDamage = damage is null, Element = damage ?? DamageElement.Piercing,
            Ring = ring, Streak = streak, Vuln = Flag("Vuln") == true, Yield = Flag("Yield") == true,
            Imperil = Flag("Imperil") == true
        };
    }

    /// <summary>Apply only fields present in this file. Keeps the active meta, route, loot rules and gear IDs.</summary>
    public Result Apply(BotContext ctx)
    {
        var combat = ctx.TryModule<CombatModule>()?.Settings;
        var heals = ctx.TryModule<HealingModule>()?.Settings;
        var skipped = new List<string>(_skippedTables);
        // Materialize before changing any settings so invalid monster rows cannot leave a partial import.
        var rules = _monsters is { } table
            ? Enumerable.Range(0, table.Rows.Count).Select(i => Monster(table, i)).ToList() : null;
        if (rules != null && combat != null)
        {
            combat.Monsters = rules;
            combat.Vuln |= rules.Any(r => r.Vuln);
            combat.Imperil |= rules.Any(r => r.Imperil);
            combat.Yield |= rules.Any(r => r.Yield);
            ctx.Module<CombatModule>().Targets.MonstersChanged();
        }
        if (heals != null && _kits.Count > 0) heals.HealItems = _kits.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int applied = 0;
        if (ctx.TryModule<RestamModule>()?.Settings is { } rest)
        {
            if (_supplies.TryGetValue(1, out var manaKits)) rest.ManaKits = [.. manaKits];
            if (_supplies.TryGetValue(2, out var stamKits)) rest.StamKits = [.. stamKits];
            if (_supplies.TryGetValue(3, out var food)) rest.StamItems = [.. food];
        }
        if (ctx.TryModule<ManaModule>()?.Settings is { } mana)
        {
            if (_present.Contains("AssistItems"))
            {
                var sources = (_supplies.GetValueOrDefault(6) ?? []).Concat(_supplies.GetValueOrDefault(8) ?? []);
                mana.ChargeNames = sources.Where(n => n.EndsWith("Mana Charge", StringComparison.OrdinalIgnoreCase)).ToList();
                mana.StoneNames = sources.Where(n => n.EndsWith("Mana Stone", StringComparison.OrdinalIgnoreCase)).ToList();
            }
        }
        if (ctx.TryModule<RebuffModule>()?.Settings is { } buff)
        {
            if (_present.Contains("ExtraBuffSpells")) buff.ExtraSpells = [.. _extra];
            if (_present.Contains("AntiExtraBuffSpells")) buff.ExcludedSpells = [.. _excluded];
            if (_present.Contains("BuffedItems")) buff.ItemSpells = _itemSpells.ToDictionary(k => k.Key, k => k.Value.ToList());
        }
        if (_present.Contains("GemFoodItems") && ctx.TryModule<MaintenanceModule>() is { } upkeep)
            upkeep.Settings.BuffConsumables = new(_gems, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in _settings)
        {
            bool accepted = key.Equals("RechargeHandlerSet", StringComparison.OrdinalIgnoreCase)
                ? value.Table is { } t && AdvancedRecharge.Import(ctx, t)
                : MetaOptions.Set(ctx, key, value.Text);
            if (!accepted) { skipped.Add(key); continue; }
            applied++;
        }
        if (skipped.Count > 0) ctx.Engine.Log("Profile", "USD skipped: " + string.Join(", ", skipped));
        return new(applied, combat is null ? 0 : rules?.Count ?? 0, heals is null ? 0 : _kits.Count, skipped);
    }
}
