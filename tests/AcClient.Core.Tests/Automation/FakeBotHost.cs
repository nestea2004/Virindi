using AcClient.Core.Automation;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Automation;

/// <summary>
/// A pretend game for macro tests: objects you add, and every action recorded in <see cref="Sent"/>.
/// Partial, like <see cref="IBotHost"/>: a module's tests implement that module's extra members in their own file.
/// </summary>
public sealed partial class FakeBotHost : IBotHost
{
    public const uint Me = 0x50000001;
    private readonly Dictionary<uint, WorldObject> _objects = new();

    public FakeBotHost()
    {
        Add(new WorldObject(Me) { Name = "Tester", Type = ItemType.Creature, Position = new Position(0xA9B40011, new System.Numerics.Vector3(10, 10, 0), System.Numerics.Quaternion.Identity) });
    }

    /// <summary>Every action the macro took, as text ("Cast 1234 on 5", "Use 77", ...).</summary>
    public List<string> Sent { get; } = new();
    public List<string> Notices { get; } = new();

    public WorldObject Add(WorldObject o) { _objects[o.Guid] = o; ObjectAdded?.Invoke(o); return o; }
    public void Remove(uint guid) { _objects.Remove(guid); ObjectRemoved?.Invoke(guid); }
    public void Say(ChatLine line) => Chat?.Invoke(line);
    public void RaiseHealth(uint guid, float fraction) => HealthUpdated?.Invoke(guid, fraction);
    public void RaiseCombatNotice(CombatNotice n) => CombatNotice?.Invoke(n);
    public void RaiseAttackDone(uint error = 0) => AttackDone?.Invoke(error);
    public void RaiseUseDone(uint error = 0) => UseDone?.Invoke(error);

    public uint? PlayerGuid { get; set; } = Me;
    public WorldObject? Player => PlayerGuid is { } g ? Find(g) : null;
    public IReadOnlyCollection<WorldObject> Objects => _objects.Values.ToList();
    public WorldObject? Find(uint guid) => _objects.TryGetValue(guid, out var o) ? o : null;
    public CharacterSheet Sheet { get; } = new();
    public Spellbook Spellbook { get; } = new();
    public EnchantmentRegistry Enchantments { get; } = new();
    public FakeSteering FakeSteering { get; } = new();
    public ISteering Steering => FakeSteering;

    public void SetCombatMode(CombatMode mode) => Sent.Add($"CombatMode {mode}");
    public void Attack(uint target, AttackHeight height, float power, bool missile) => Sent.Add($"Attack {target:X} {height} {power:F2}{(missile ? " missile" : "")}");
    public void CancelAttack() => Sent.Add("CancelAttack");
    public void Cast(uint spellId, uint? target = null) => Sent.Add(target is { } t ? $"Cast {spellId} on {t:X}" : $"Cast {spellId}");
    public void Use(uint guid) => Sent.Add($"Use {guid:X}");
    public void UseWithTarget(uint source, uint target) => Sent.Add($"UseWith {source:X} {target:X}");
    public void MoveItem(uint item, uint container, int placement = 0) => Sent.Add($"Move {item:X} to {container:X}");
    public void Wield(uint item, AcClient.Core.World.Inventory.EquipMask location) => Sent.Add($"Wield {item:X} {location}");
    public void Give(uint target, uint item, int amount) => Sent.Add($"Give {item:X} x{amount} to {target:X}");
    public void Say(string text) => Sent.Add($"Say {text}");
    public void Tell(string target, string text) => Sent.Add($"Tell {target}: {text}");
    public void QueryHealth(uint guid) => Sent.Add($"QueryHealth {guid:X}");
    public void Appraise(uint guid) => Sent.Add($"Appraise {guid:X}");
    public void Notify(string text) => Notices.Add(text);

    public event Action<ChatLine>? Chat;
    public event Action<WorldObject>? ObjectAdded;
    public event Action<uint>? ObjectRemoved;
    public event Action<uint, float>? HealthUpdated;
    public event Action<CombatNotice>? CombatNotice;
    public event Action<uint>? AttackDone;
    public event Action<uint>? UseDone;
}

public sealed class FakeSteering : ISteering
{
    public float? Heading { get; private set; }
    public bool Running { get; private set; }
    public void Steer(float heading, bool run) { Heading = heading; Running = run; }
    public void Stop() { Heading = null; Running = false; }
    public bool IsSteering => Heading is not null;
}

public sealed partial class FakeBotHost
{
    public event Action<GameMessage>? PluginsMessage;
    public void ServerSends(GameMessage m) => PluginsMessage?.Invoke(m);
    public void PluginsTrade(TradeAction action, uint who = 0) => Sent.Add($"Trade {action} {who:X}");
    public void PluginsSplit(uint stack, uint container, int slot, int amount) => Sent.Add($"Split {amount} of {stack:X} to {container:X} slot {slot}");
}
