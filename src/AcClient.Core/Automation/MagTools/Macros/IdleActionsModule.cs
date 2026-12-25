using AcClient.Core.Automation.Buffs;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Character;

namespace AcClient.Core.Automation.MagTools.Macros;

public sealed class IdleActionsSettings
{
    /// <summary>Use an Aetheria Mana Stone on Coalesced Aetheria to reveal it.</summary>
    public bool RevealAetheria { get; set; } = true;
    /// <summary>Carve hearts (" Heart") with an Intricate Carving Tool (lockpick trained).</summary>
    public bool CarveHearts { get; set; }
    /// <summary>Mend "Shattered ... Key"s with an Intricate Carving Tool (lockpick trained).</summary>
    public bool FixShatteredKeys { get; set; }
    /// <summary>Put Aged Legendary Keys on a Burning Sands Keyring when no chest is near.</summary>
    public bool RingKeys { get; set; }
    /// <summary>Take keys off a Burning Sands Keyring (with a carving tool) when a chest is near.</summary>
    public bool DeringKeys { get; set; }
}

/// <summary>
/// Inventory chores done while the character stands idle in peace stance, after Mag-Tools by
/// Mag-nus: revealing Aetheria, carving hearts, mending shattered keys, and putting Aged
/// Legendary Keys on (or off) a Burning Sands Keyring. One use every few seconds, never while
/// the macro is busy with something; a confirmation a carving asks for is answered yes.
/// </summary>
public sealed class IdleActionsModule : MagToolsFeature<IdleActionsSettings>
{
    public override string Name => "MagIdleActions";
    public override bool Enabled => Settings.RevealAetheria || Settings.CarveHearts || Settings.FixShatteredKeys || Settings.RingKeys || Settings.DeringKeys;

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(4), IntervalWithChestOpen = TimeSpan.FromSeconds(2);
    /// <summary>How near a chest has to be for the keyring to give keys up rather than take them.</summary>
    public const double ChestRange = 10;
    // PropertyInt: keys held on a keyring, uses left.
    public const uint KeysHeldProperty = 193, UsesRemainingProperty = 92;
    public const uint LockpickSkill = 23;
    public const int KeyringCapacity = 24;

    /// <summary>An Aetheria still not revealed after this many goes is left alone (the server refuses, or it already is).</summary>
    public const int MostTries = 3;
    private readonly Dictionary<uint, int> _tries = new();
    private DateTime _next;

    /// <summary>The last use made, for the page.</summary>
    public string LastAction { get; private set; } = "";

    public override void Background(BotContext ctx)
    {
        if (!Enabled) return; // the engine runs every module's Background, enabled or not
        var host = ctx.Host;
        if (ctx.Now < _next || host.PlayerGuid is null) return;
        bool chestOpen = host.MagOpenContainerObjects.Any(c => c.Name.EndsWith(" Chest", StringComparison.OrdinalIgnoreCase));
        _next = ctx.Now + (chestOpen ? IntervalWithChestOpen : Interval);
        // Only when nothing else is going on: peace stance, macro idle, no item in motion.
        if (host.BuffsCombatMode != CombatMode.NonCombat || ctx.Busy || ctx.Engine.State != MacroState.Idle) return;
        if (Choose(ctx) is not { } use) return;
        host.UseWithTarget(use.Tool.Guid, use.Target.Guid);
        _tries[use.Target.Guid] = _tries.GetValueOrDefault(use.Target.Guid) + 1;
        if (use.MayConfirm) ctx.TryModule<AutoConfirmModule>()?.Expect(TimeSpan.FromSeconds(5));
        LastAction = $"{use.What}: {use.Tool.Name} on {use.Target.Name}";
        ctx.Log(this, LastAction, BotLogLevel.Action);
        ctx.Wait(TimeSpan.FromSeconds(1.5));
    }

    public readonly record struct IdleUse(string What, WorldObject Tool, WorldObject Target, bool MayConfirm);

    /// <summary>The next chore to do, or null when there is none.</summary>
    public IdleUse? Choose(BotContext ctx)
    {
        var host = ctx.Host;
        var items = Belongings.Items(host).ToList();
        WorldObject? Named(string name) => items.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        bool lockpick = host.MagSkillTraining(LockpickSkill) >= SkillTraining.Trained;
        var carver = Named("Intricate Carving Tool");

        if (Settings.RevealAetheria && Named("Aetheria Mana Stone") is { } stone
            && items.FirstOrDefault(i => i.Name.Equals("Coalesced Aetheria", StringComparison.OrdinalIgnoreCase) && _tries.GetValueOrDefault(i.Guid) < MostTries) is { } aetheria)
            return new IdleUse("Revealing Aetheria", stone, aetheria, false);
        if (Settings.CarveHearts && lockpick && carver is not null
            && items.FirstOrDefault(i => (i.Type & ItemType.Misc) != 0 && i.Name.EndsWith(" Heart", StringComparison.OrdinalIgnoreCase)) is { } heart)
            return new IdleUse("Carving a heart", carver, heart, true);
        if (Settings.FixShatteredKeys && lockpick && carver is not null
            && items.FirstOrDefault(i => i.Name.StartsWith("Shattered ", StringComparison.OrdinalIgnoreCase) && i.Name.EndsWith(" Key", StringComparison.OrdinalIgnoreCase)) is { } shattered)
            return new IdleUse("Mending a key", carver, shattered, true);

        if (!(Settings.RingKeys || Settings.DeringKeys) || host.MagOpenContainerObjects.Count > 0 && !Settings.DeringKeys) return null;
        var keyrings = items.Where(i => i.Name.Equals("Burning Sands Keyring", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var ring in keyrings.Where(r => host.BuffsAppraisal(r.Guid) is null)) host.Appraise(ring.Guid);
        var chest = host.Objects.Where(o => o.Name.EndsWith(" Chest", StringComparison.OrdinalIgnoreCase) && !Belongings.IsMine(host, o))
            .OrderBy(o => Belongings.FromMe(host, o)).FirstOrDefault();
        bool chestNear = chest is not null && Belongings.FromMe(host, chest) <= ChestRange;
        var key = items.FirstOrDefault(i => (i.Type & ItemType.Key) != 0 && i.Name.Equals("Aged Legendary Key", StringComparison.OrdinalIgnoreCase));
        int Held(WorldObject r) => host.BuffsAppraisal(r.Guid)?.Ints.GetValueOrDefault(KeysHeldProperty) ?? 0;
        int Uses(WorldObject r) => host.BuffsAppraisal(r.Guid)?.Ints.GetValueOrDefault(UsesRemainingProperty) ?? 0;

        if (Settings.RingKeys && !chestNear && host.MagOpenContainerObjects.Count == 0 && key is not null)
        {
            // The fullest ring that still has room and uses; among empty ones, the most worn.
            var ring = keyrings.Where(r => host.BuffsAppraisal(r.Guid) is not null && Uses(r) > 0 && Held(r) < KeyringCapacity)
                .OrderByDescending(Held).ThenBy(Uses).FirstOrDefault();
            if (ring is not null) return new IdleUse("Putting a key on the ring", ring, key, false);
        }
        if (Settings.DeringKeys && chestNear && carver is not null && key is null
            && keyrings.FirstOrDefault(r => Held(r) > 0) is { } full)
            return new IdleUse("Taking a key off the ring", carver, full, false);
        return null;
    }
}
