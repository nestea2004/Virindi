using System.Collections.Concurrent;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Quests;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>The game for meta expressions, read and driven through LifeTank's <see cref="IBotHost"/>.</summary>
public sealed class BotHostMetaWorld : IMetaWorld, IDisposable
{
    private readonly IBotHost _host;
    private readonly ConcurrentDictionary<uint, float> _health = new();
    private readonly ConcurrentDictionary<uint, DateTimeOffset> _appraised = new();

    public BotHostMetaWorld(IBotHost host)
    {
        _host = host;
        _host.HealthUpdated += OnHealth;
        _host.ObjectRemoved += OnRemoved;
        _host.LootAppraised += OnAppraised;
    }

    public void Dispose()
    {
        _host.HealthUpdated -= OnHealth;
        _host.ObjectRemoved -= OnRemoved;
        _host.LootAppraised -= OnAppraised;
    }

    private void OnHealth(uint guid, float fraction) => _health[guid] = fraction;
    private void OnRemoved(uint guid) { _health.TryRemove(guid, out _); _appraised.TryRemove(guid, out _); }
    private void OnAppraised(ItemAppraisal a) => _appraised[a.Guid] = DateTimeOffset.UtcNow;

    private CharacterStats Stats => _host.ExprCharacter;

    // ---- the player

    public WorldObject? Player => _host.Player;
    public string CharacterName => _host.Sheet.Name.Length > 0 ? _host.Sheet.Name : Stats.Name.Length > 0 ? Stats.Name : _host.Player?.Name ?? "";
    public Position? Position => _host.NavPosition;
    public bool Portaling => _host.NavTeleporting;
    public CombatMode CombatMode => _host.BuffsCombatMode;
    public void SetCombatMode(CombatMode mode) => _host.SetCombatMode(mode);

    private ItemAppraisal? Self => _host.PlayerGuid is { } me ? _host.BuffsAppraisal(me) : null;

    public int? CharacterInt(uint key)
    {
        var s = Stats;
        switch (key)
        {
            case CharacterStats.PropLevel: return _host.SocialLevel;
            case CharacterStats.PropDeaths: return s.Deaths;
            case CharacterStats.PropAvailableSkillCredits: return s.SkillCredits;
            case CharacterStats.PropTotalSkillCredits: return s.TotalSkillCredits;
            case CharacterStats.PropHeritage: return s.Heritage != 0 ? s.Heritage : _host.Sheet.Heritage;
            case CharacterStats.PropGender: return s.Gender;
            case CharacterStats.PropAge: return s.Age;
            case CharacterStats.PropCharacterTitle: return s.TitleId;
            case CharacterStats.PropNumTitles: return s.TitleCount;
            case CharacterStats.PropContainersCapacity: return s.PackSlots ?? PlayerInventory.DefaultSidePacks;
            case Prop.Int.EncumbranceVal: return Carried.Sum(o => o.Details.Burden ?? 0);
        }
        return s.Int(key) ?? Self?.Int(key); // the sheet is kept up to date; an appraisal of oneself is of its moment
    }

    public long? CharacterInt64(uint key) => key switch
    {
        CharacterStats.PropTotalXp => _host.SocialTotalXp,
        CharacterStats.PropAvailableXp => Stats.UnassignedXp,
        _ => Self is { } a && a.Int64s.TryGetValue(key, out long v) ? v : null,
    };

    public double? CharacterDouble(uint key) => Self?.Float(key);
    public bool? CharacterBool(uint key) => Self is { } a && a.Bools.TryGetValue(key, out bool v) ? v : null;

    public string? CharacterString(uint key) => key == CharacterStats.PropName ? CharacterName : Self?.String(key);

    private static VitalId? Vital(int id) => id switch { 1 => VitalId.Health, 2 => VitalId.Stamina, 3 => VitalId.Mana, _ => null };

    private Vital SheetVital(int id) => id switch { 1 => _host.Sheet.Health, 2 => _host.Sheet.Stamina, _ => _host.Sheet.Mana };

    public uint VitalBase(int vital)
    {
        if (Vital(vital) is not { } v) return 0;
        lock (Stats.SyncRoot)
            if (Stats.Loaded) return Stats.VitalMax(v);
        return SheetVital(vital).Max;
    }

    public uint VitalCurrent(int vital) => Vital(vital) is null ? 0 : SheetVital(vital).Current;

    public uint VitalMax(int vital)
    {
        if (Vital(vital) is null) return 0;
        uint max = SheetVital(vital).Max;
        return max != 0 ? max : VitalBase(vital);
    }

    public int SkillTraining(uint skill)
    {
        lock (Stats.SyncRoot)
            return Stats.FindSkill(skill) is { } s ? (int)s.Training : 0;
    }

    private SkillInfo? SkillInfo(uint skill) => _host.ExprSkills is { } t && t.TryGetValue(skill, out var info) ? info : null;

    public uint SkillBase(uint skill) { lock (Stats.SyncRoot) return Stats.SkillBase(skill, SkillInfo(skill)); }
    public uint SkillBuffed(uint skill) { lock (Stats.SyncRoot) return Stats.SkillBuffed(skill, SkillInfo(skill)); }

    public uint AttributeBase(int attribute)
    {
        if (attribute is < 1 or > 6) return 0;
        lock (Stats.SyncRoot) return Stats.Attribute((AttributeId)attribute).Base;
    }

    public uint AttributeBuffed(int attribute)
    {
        if (attribute is < 1 or > 6) return 0;
        lock (Stats.SyncRoot) return Stats.AttributeCurrent((AttributeId)attribute);
    }

    public int VitaePercent => _host.Enchantments.Snapshot().Where(e => e.Spell.IsVitae).Select(e => e.Spell.VitaePenaltyPercent).DefaultIfEmpty(0).Max();

    // ---- spells

    public bool KnowsSpell(uint id) => _host.Spellbook.Knows(id);
    public IReadOnlyList<uint> KnownSpells => _host.Spellbook.Known;
    public SpellInfo? Spell(uint id) => _host.BuffsSpellTable.TryGetValue(id, out var s) ? s : null;

    public SpellInfo? SpellByName(string name) =>
        _host.BuffsSpellTable.Values.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public SpellComponentInfo? Component(uint id) => _host.ExprComponents?.GetValueOrDefault(id);

    public double? SpellRemaining(uint id)
    {
        double? best = null;
        foreach (var e in _host.Enchantments.Snapshot())
            if (e.Spell.SpellId == id && (best is null || e.Remaining > best)) best = e.Remaining;
        return best;
    }

    // ---- objects

    public IReadOnlyCollection<WorldObject> Objects => _host.Objects;
    public WorldObject? Find(uint id) => _host.Find(id);
    public IReadOnlyList<WorldObject> Carried => Belongings.Items(_host).ToList();
    public bool IsCarried(uint id) => _host.Find(id) is { } o && Belongings.IsMine(_host, o);
    public WorldObject? EquippedAt(EquipMask slot) => _host.CombatEquippedAt(slot);
    public int FreeItemSlots => _host.LootFreeSlots;
    public uint? OpenContainer => _host.ExprOpenContainer;
    public uint? Selected => _host.ExprSelected;
    public bool Select(uint id) => _host.ExprSelect(id);
    public ItemAppraisal? Appraisal(uint id) => _host.BuffsAppraisal(id);
    public void RequestAppraisal(uint id) => _host.Appraise(id);
    public DateTimeOffset? AppraisedAt(uint id) => _appraised.TryGetValue(id, out var at) ? at : null;

    public float? Health(uint id)
    {
        if (id == _host.PlayerGuid && _host.Sheet.Health.Max > 0) return _host.Sheet.Health.Fraction;
        return _health.TryGetValue(id, out float f) ? f : null;
    }

    // ---- actions

    /// <summary>Uses an object; one in the open corpse or chest is picked up, as the game's own client does.</summary>
    public void Use(uint id)
    {
        if (_host.ExprOpenContainer is { } open and not 0 && _host.Find(id) is { } o && o.ContainerId == open && _host.PlayerGuid is { } me && open != me) _host.MoveItem(id, me, 0);
        else _host.Use(id);
    }
    public void UseWithTarget(uint source, uint target) => _host.UseWithTarget(source, target);
    public void Give(uint target, uint item, int amount) => _host.Give(target, item, amount);
    public void Cast(uint spellId, uint? target) => _host.Cast(spellId, target);
    public void Wield(uint item, EquipMask slot) => _host.Wield(item, slot);
    public void Salvage(uint ust, IReadOnlyList<uint> items) => _host.LootSalvage(ust, items);

    public void ChatBox(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        if (text[0] is '/' or '@' && _host.ExprCommand(text)) return;
        if (text[0] == '/')
        {
            // The usual chat commands, for when no command handler is wired.
            int space = text.IndexOf(' ');
            string verb = (space < 0 ? text[1..] : text[1..space]).ToLowerInvariant(), rest = space < 0 ? "" : text[(space + 1)..].Trim();
            switch (verb)
            {
                case "s" or "say": if (rest.Length > 0) _host.Say(rest); return;
                case "f" or "fellow" or "fellowship": if (rest.Length > 0) _host.SocialFellowshipSay(rest); return;
                case "t" or "tell":
                {
                    int comma = rest.IndexOf(',');
                    if (comma > 0) _host.Tell(rest[..comma].Trim(), rest[(comma + 1)..].Trim());
                    return;
                }
            }
            _host.Notify("Meta: no command handler took \"" + text + "\"");
            return;
        }
        _host.Say(text);
    }

    public void Echo(string text, int color) => _host.Notify(text);
    public bool PasteInChat(string text) => _host.ExprChatPaste(text);
    public ISteering Steering => _host.Steering;

    // ---- social, world

    public Fellowship? Fellowship => _host.SocialFellowship;
    public QuestLog? Quests => _host.ExprQuests;
    public string Account => _host.ExprAccount;
    public string WorldName => _host.ExprWorldName;
    public double ServerTime => _host.ExprServerTime;
}
