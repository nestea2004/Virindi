using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Combat;

/// <summary>Where a melee or missile attack is aimed (AttackHeight).</summary>
public enum AttackHeight : uint
{
    High = 1,
    Medium = 2,
    Low = 3,
}

/// <summary>Damage kinds (DamageType bits).</summary>
[Flags]
public enum DamageType : uint
{
    None = 0, Slash = 0x1, Pierce = 0x2, Bludgeon = 0x4, Cold = 0x8, Fire = 0x10, Acid = 0x20,
    Electric = 0x40, Health = 0x80, Stamina = 0x100, Mana = 0x200, Nether = 0x400,
}

/// <summary>The body part a hit landed on (DamageLocation).</summary>
public enum DamageLocation : uint
{
    Head = 0, Chest = 1, Abdomen = 2, UpperArm = 3, LowerArm = 4, Hand = 5, UpperLeg = 6, LowerLeg = 7, Foot = 8,
}

public enum CombatNoticeKind
{
    /// <summary>You hit something.</summary>
    YouHit,
    /// <summary>Something hit you.</summary>
    YouWereHit,
    /// <summary>Your target evaded you.</summary>
    TheyEvaded,
    /// <summary>You evaded an attack.</summary>
    YouEvaded,
    /// <summary>You died (the server's death message).</summary>
    YouDied,
    /// <summary>You killed something (the server's death message).</summary>
    YouKilled,
}

/// <summary>
/// One combat notification. <see cref="Name"/> is the other party, or the whole message for
/// deaths and kills; <see cref="Percent"/> is the share of the victim's health the hit took.
/// </summary>
public sealed record CombatNotice(
    CombatNoticeKind Kind,
    string Name,
    DamageType DamageType = DamageType.None,
    double Percent = 0,
    uint Damage = 0,
    DamageLocation Location = DamageLocation.Chest,
    bool Critical = false,
    ulong Conditions = 0)
{
    /// <summary>The line the chat window shows for this notice.</summary>
    public string Text => Kind switch
    {
        CombatNoticeKind.YouHit =>
            $"{Prefix}You {Verb(DamageType)} {Name} for {Points(Damage)} of {Describe(DamageType)} damage!",
        CombatNoticeKind.YouWereHit =>
            $"{Prefix}{Name} {ThirdPerson(Verb(DamageType))} your {Describe(Location)} for {Points(Damage)} of {Describe(DamageType)} damage!",
        CombatNoticeKind.TheyEvaded => $"{Name} evaded your attack.",
        CombatNoticeKind.YouEvaded => $"You evaded {Name}!",
        _ => Name,
    };

    /// <summary>Your own attacks show as CombatSelf, everything aimed at you as CombatEnemy.</summary>
    public ChatMessageType ChatType => Kind is CombatNoticeKind.YouHit or CombatNoticeKind.TheyEvaded or CombatNoticeKind.YouKilled
        ? ChatMessageType.CombatSelf
        : ChatMessageType.CombatEnemy;

    public ChatLine ToChatLine() => new(ChatType, "", Text);

    private const ulong SneakAttack = 0x4;

    private string Prefix => (Critical ? "Critical hit! " : "") + ((Conditions & SneakAttack) != 0 ? "Sneak attack! " : "");

    private static string Points(uint damage) => damage == 1 ? "1 point" : $"{damage} points";

    private static string Verb(DamageType type) => type switch
    {
        _ when (type & DamageType.Slash) != 0 => "slash",
        _ when (type & DamageType.Pierce) != 0 => "stab",
        _ when (type & DamageType.Bludgeon) != 0 => "smash",
        _ when (type & DamageType.Fire) != 0 => "burn",
        _ when (type & DamageType.Cold) != 0 => "freeze",
        _ when (type & DamageType.Acid) != 0 => "corrode",
        _ when (type & DamageType.Electric) != 0 => "shock",
        _ when (type & DamageType.Nether) != 0 => "wither",
        _ => "hit",
    };

    private static string ThirdPerson(string verb) => verb.EndsWith("sh") ? verb + "es" : verb + "s";

    private static string Describe(DamageType type) => type switch
    {
        DamageType.Slash => "slashing",
        DamageType.Pierce => "piercing",
        DamageType.Bludgeon => "bludgeoning",
        DamageType.Cold => "cold",
        DamageType.Fire => "fire",
        DamageType.Acid => "acid",
        DamageType.Electric => "lightning",
        DamageType.Nether => "nether",
        DamageType.Health => "health",
        DamageType.Stamina => "stamina",
        DamageType.Mana => "mana",
        _ => "physical",
    };

    private static string Describe(DamageLocation location) => location switch
    {
        DamageLocation.UpperArm => "upper arm",
        DamageLocation.LowerArm => "lower arm",
        DamageLocation.UpperLeg => "upper leg",
        DamageLocation.LowerLeg => "lower leg",
        _ => location.ToString().ToLowerInvariant(),
    };
}

/// <summary>Builders for the combat and magic game actions, and parsers for their game events.</summary>
public static class CombatMessages
{
    // ------------------------------------------------------------------ client -> server

    /// <summary>TargetedMeleeAttack (0x0008): target guid, attack height, power 0..1.</summary>
    public static GameMessage MeleeAttack(uint sequence, uint target, AttackHeight height, float power) =>
        ClientMessages.GameAction(sequence, GameActionType.TargetedMeleeAttack,
            w => w.Write(target).Write((uint)height).Write(Math.Clamp(power, 0f, 1f)));

    /// <summary>TargetedMissileAttack (0x000A): target guid, attack height, accuracy 0..1.</summary>
    public static GameMessage MissileAttack(uint sequence, uint target, AttackHeight height, float accuracy) =>
        ClientMessages.GameAction(sequence, GameActionType.TargetedMissileAttack,
            w => w.Write(target).Write((uint)height).Write(Math.Clamp(accuracy, 0f, 1f)));

    /// <summary>CancelAttack (0x01B7): stops a repeating attack. No body.</summary>
    public static GameMessage CancelAttack(uint sequence) =>
        ClientMessages.GameAction(sequence, GameActionType.CancelAttack);

    /// <summary>CastTargetedSpell (0x004A): target guid, then spell id.</summary>
    public static GameMessage CastTargeted(uint sequence, uint target, uint spellId) =>
        ClientMessages.GameAction(sequence, GameActionType.CastTargetedSpell, w => w.Write(target).Write(spellId));

    /// <summary>CastUntargetedSpell (0x0048): spell id.</summary>
    public static GameMessage CastUntargeted(uint sequence, uint spellId) =>
        ClientMessages.GameAction(sequence, GameActionType.CastUntargetedSpell, w => w.Write(spellId));

    /// <summary>AddSpellFavorite (0x01E3): spell id, 0-based position on the bar, bar (0..7).</summary>
    public static GameMessage AddSpellFavorite(uint sequence, uint spellId, uint position, uint bar) =>
        ClientMessages.GameAction(sequence, GameActionType.AddSpellFavorite, w => w.Write(spellId).Write(position).Write(bar));

    /// <summary>RemoveSpellFavorite (0x01E4): spell id, bar (0..7).</summary>
    public static GameMessage RemoveSpellFavorite(uint sequence, uint spellId, uint bar) =>
        ClientMessages.GameAction(sequence, GameActionType.RemoveSpellFavorite, w => w.Write(spellId).Write(bar));

    // ------------------------------------------------------------------ server -> client (after the GameEvent header)

    /// <summary>
    /// Reads a combat notification event, or returns null for other event types. The reader
    /// must sit just after the GameEvent header.
    /// </summary>
    public static CombatNotice? ReadNotice(GameEventType type, ref PacketReader r)
    {
        switch (type)
        {
            case GameEventType.AttackerNotification:
            {
                string defender = r.ReadString16L();
                var damageType = (DamageType)r.ReadUInt32();
                double percent = r.ReadDouble();
                uint damage = r.ReadUInt32();
                bool critical = r.ReadUInt32() != 0;
                ulong conditions = r.ReadUInt64();
                return new CombatNotice(CombatNoticeKind.YouHit, defender, damageType, percent, damage, DamageLocation.Chest, critical, conditions);
            }
            case GameEventType.DefenderNotification:
            {
                string attacker = r.ReadString16L();
                var damageType = (DamageType)r.ReadUInt32();
                double percent = r.ReadDouble();
                uint damage = r.ReadUInt32();
                var location = (DamageLocation)r.ReadUInt32();
                bool critical = r.ReadUInt32() != 0;
                ulong conditions = r.ReadUInt64();
                return new CombatNotice(CombatNoticeKind.YouWereHit, attacker, damageType, percent, damage, location, critical, conditions);
            }
            case GameEventType.EvasionAttackerNotification:
                return new CombatNotice(CombatNoticeKind.TheyEvaded, r.ReadString16L());
            case GameEventType.EvasionDefenderNotification:
                return new CombatNotice(CombatNoticeKind.YouEvaded, r.ReadString16L());
            case GameEventType.VictimNotification:
                return new CombatNotice(CombatNoticeKind.YouDied, r.ReadString16L());
            case GameEventType.KillerNotification:
                return new CombatNotice(CombatNoticeKind.YouKilled, r.ReadString16L());
            default:
                return null;
        }
    }

    /// <summary>RemoveSpell (0x01A8): spell id.</summary>
    public static GameMessage RemoveSpell(uint sequence, uint spellId) =>
        ClientMessages.GameAction(sequence, GameActionType.RemoveSpell, w => w.Write(spellId));

    /// <summary>MagicUpdateSpell / MagicRemoveSpell: ushort spell id, ushort layer.</summary>
    public static uint ReadSpellId(ref PacketReader r)
    {
        uint spell = r.ReadUInt16();
        r.ReadUInt16(); // layer
        return spell;
    }
}
