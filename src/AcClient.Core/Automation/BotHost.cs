using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation;

/// <summary>
/// Everything a macro module sees of the game and can do in it. A partial interface: a module
/// that needs more adds members in its own file (and implements them in its own part of
/// <see cref="GameClientBotHost"/> and the tests' fake host), so modules never edit a shared file.
/// </summary>
public partial interface IBotHost
{
    /// <summary>The player's guid, or null when not in the world.</summary>
    uint? PlayerGuid { get; }
    WorldObject? Player { get; }
    /// <summary>Every object the client knows (in the world, carried, worn). Snapshot per call.</summary>
    IReadOnlyCollection<WorldObject> Objects { get; }
    WorldObject? Find(uint guid);
    CharacterSheet Sheet { get; }
    /// <summary>Burden units carried at 100%, with buffs and augmentations where they are known.</summary>
    int BurdenCapacity => World.Inventory.Burden.Capacity(Sheet.Strength);
    Spellbook Spellbook { get; }
    EnchantmentRegistry Enchantments { get; }
    ISteering Steering { get; }

    void SetCombatMode(CombatMode mode);
    void Attack(uint target, AttackHeight height, float power, bool missile);
    void CancelAttack();
    void Cast(uint spellId, uint? target = null);
    void Use(uint guid);
    void UseWithTarget(uint source, uint target);
    void MoveItem(uint item, uint container, int placement = 0);
    void Wield(uint item, World.Inventory.EquipMask location);
    void Give(uint target, uint item, int amount);
    void Say(string text);
    void Tell(string target, string text);
    void QueryHealth(uint guid);
    void Appraise(uint guid);
    /// <summary>Shows a line to the player only (in the chat window), not to the server.</summary>
    void Notify(string text);

    event Action<ChatLine>? Chat;
    event Action<WorldObject>? ObjectAdded;
    event Action<uint>? ObjectRemoved;
    event Action<uint, float>? HealthUpdated;
    event Action<CombatNotice>? CombatNotice;
    event Action<uint>? AttackDone;
    event Action<uint>? UseDone;
}

/// <summary>The real game, through <see cref="GameClient"/>. Partial: modules add their own members in their own files.</summary>
public sealed partial class GameClientBotHost : IBotHost
{
    private readonly GameClient _client;

    /// <param name="post">
    /// Runs a callback on the thread that ticks the engine. The client raises its events on the
    /// network thread; every host event is passed through this, so modules see them in order on the
    /// game thread. Null runs them at once (tests, a single-threaded caller).
    /// </param>
    public GameClientBotHost(GameClient client, ISteering? steering = null, Action<string>? notify = null, Action<Action>? post = null)
    {
        _client = client;
        Steering = steering ?? new NullSteering();
        _notify = notify;
        _post = post ?? (a => a());
        client.Chat += line => _post(() => Chat?.Invoke(line));
        client.ObjectAdded += o => _post(() => ObjectAdded?.Invoke(o));
        client.ObjectRemoved += g => _post(() => ObjectRemoved?.Invoke(g));
        client.HealthUpdated += (g, f) => _post(() => HealthUpdated?.Invoke(g, f));
        client.CombatNotice += n => _post(() => CombatNotice?.Invoke(n));
        client.AttackDone += e => _post(() => AttackDone?.Invoke(e));
        client.UseDone += e => _post(() => UseDone?.Invoke(e));
    }

    private readonly Action<Action> _post;

    /// <summary>For a module's own partial members: pass a client event through to the game thread.</summary>
    public void Post(Action a) => _post(a);

    private readonly Action<string>? _notify;

    /// <summary>The client itself, for a module's own partial members.</summary>
    public GameClient Client => _client;

    public uint? PlayerGuid => _client.PlayerGuid;
    public WorldObject? Player => _client.Player;
    public IReadOnlyCollection<WorldObject> Objects => _client.Objects.Values.ToList();
    public WorldObject? Find(uint guid) => _client.Objects.TryGetValue(guid, out var o) ? o : null;
    public CharacterSheet Sheet => _client.Sheet;
    public int BurdenCapacity => _client.BurdenCapacity is > 0 and var known ? known : World.Inventory.Burden.Capacity(_client.Sheet.Strength);
    public Spellbook Spellbook => _client.Spellbook;
    public EnchantmentRegistry Enchantments => _client.Enchantments;
    public ISteering Steering { get; set; }

    public void SetCombatMode(CombatMode mode) => _client.SetCombatMode(mode);
    public void Attack(uint target, AttackHeight height, float power, bool missile) => _client.Attack(target, height, power, missile);
    public void CancelAttack() => _client.CancelAttack();
    public void Cast(uint spellId, uint? target = null) => _client.Cast(spellId, target);
    /// <summary>
    /// Uses something the way the retail client does, which plugins rely on (RynthAi equips its wand
    /// this way): equipment carried in a pack is wielded instead, after what is in the way is put
    /// away, and equipment worn goes back into the pack. The server never sees a Use for those;
    /// ACE answers one with "ActOnUse ... undefined". Everything else is a plain Use.
    /// </summary>
    public void Use(uint guid)
    {
        if (UseOfEquipment(guid)) return;
        if (UseInOpenContainer(guid)) return;
        if (_client.PlayerGuid is { } me && Find(guid) is { } lying && World.Interaction.Interactions.UsePicksUp(lying)) { _client.MoveItem(guid, me, 0); return; }
        _client.Use(guid);
    }

    /// <summary>
    /// "Use" on an item in the open corpse or chest (or a pack in it) is a pick-up into the main pack
    /// in the retail client; ACE does nothing with a Use for it (RynthAi's and Mag-Tools' /mt loot).
    /// </summary>
    private bool UseInOpenContainer(uint guid)
    {
        if (_client.PlayerGuid is not { } me || Find(guid) is null) return false;
        var open = _client.Inventory.OpenContainers.Select(c => c.Guid).ToHashSet();
        if (open.Count == 0) return false;
        uint ContainerOf(uint id) => Find(id) is { ContainerId: not 0 } o ? o.ContainerId : _client.Inventory.ContainerOf(id);
        uint holder = ContainerOf(guid);
        if (holder == 0 || (!open.Contains(holder) && !open.Contains(ContainerOf(holder)))) return false;
        _client.MoveItem(guid, me, 0);
        return true;
    }

    private bool UseOfEquipment(uint guid)
    {
        if (_client.PlayerGuid is not { } me || Find(guid) is not { } item || !item.Details.CanWield) return false;
        if (item.WielderId == me)
        {
            _client.MoveItem(guid, me, 0);
            return true;
        }
        bool carried = item.ContainerId == me || (item.ContainerId != 0 && Find(item.ContainerId)?.ContainerId == me);
        if (!carried) return false;
        var equipped = _client.Objects.Values
            .Where(o => o.WielderId == me && o.Details.CurrentWieldedLocation != World.Inventory.EquipMask.None)
            .Select(o => (o.Details.CurrentWieldedLocation, o)).ToList();
        var location = WieldLocation(item.Details.ValidLocations, equipped.Aggregate(World.Inventory.EquipMask.None, (a, e) => a | e.Item1));
        foreach (var other in World.Inventory.WieldConflicts.For(guid, location, equipped))
            _client.MoveItem(other.Guid, me, 0);
        _client.Wield(guid, location);
        return true;
    }

    /// <summary>Where a wield goes: a free side of a ring or bracelet pair, else the item's whole mask.</summary>
    internal static World.Inventory.EquipMask WieldLocation(World.Inventory.EquipMask valid, World.Inventory.EquipMask used)
    {
        foreach (var pair in new[] { World.Inventory.EquipMask.FingerWearLeft | World.Inventory.EquipMask.FingerWearRight, World.Inventory.EquipMask.WristWearLeft | World.Inventory.EquipMask.WristWearRight })
        {
            if ((valid & pair) != pair) continue;
            var low = (World.Inventory.EquipMask)((uint)pair & (uint)-(int)(uint)pair);
            var high = pair & ~low;
            return (used & low) == 0 ? low : (used & high) == 0 ? high : low;
        }
        return valid;
    }
    public void UseWithTarget(uint source, uint target) => _client.UseWithTarget(source, target);
    public void MoveItem(uint item, uint container, int placement = 0) => _client.MoveItem(item, container, placement);
    public void Wield(uint item, World.Inventory.EquipMask location) => _client.Wield(item, location);
    public void Give(uint target, uint item, int amount) => _client.Give(target, item, amount);
    public void Say(string text) => _client.Say(text);
    public void Tell(string target, string text) => _client.Tell(target, text);
    public void QueryHealth(uint guid)
    {
        // A queued plugin request can outlive the connection (or run in an offline preview).
        if (_client.Stage != ClientStage.Disconnected) _client.QueryHealth(guid);
    }
    public void Appraise(uint guid) => _client.Appraise(guid);
    public void Notify(string text) => _notify?.Invoke(text);

    public event Action<ChatLine>? Chat;
    public event Action<WorldObject>? ObjectAdded;
    public event Action<uint>? ObjectRemoved;
    public event Action<uint, float>? HealthUpdated;
    public event Action<CombatNotice>? CombatNotice;
    public event Action<uint>? AttackDone;
    public event Action<uint>? UseDone;
}
