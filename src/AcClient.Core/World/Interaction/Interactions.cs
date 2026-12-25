namespace AcClient.Core.World.Interaction;

/// <summary>What using an object does, roughly: enough to choose a hint and a collision shape.</summary>
public enum InteractionKind
{
    None, Door, Portal, LifeStone, Vendor, Npc, Creature, Player, Container, Corpse, Switch, Item,
}

/// <summary>A door's state as far as the client knows it.</summary>
public enum DoorState { Unknown, Closed, Open, Locked }

/// <summary>
/// Rules for using things: classifying objects, door state from their motion and physics,
/// the hint to show, which key or lockpick to use, and how server feedback updates what we know.
/// Engine-free and stateless.
/// </summary>
public static class Interactions
{
    /// <summary>The motion a door holds while open (MotionCommand.On).</summary>
    public const uint DoorOpenMotion = 0x4000000B;
    /// <summary>The motion a door holds while closed (MotionCommand.Off).</summary>
    public const uint DoorClosedMotion = 0x4000000C;

    /// <summary>Used when the server gave no use radius; ACE's default is close to this.</summary>
    public const float DefaultUseRadius = 2f;

    private static readonly string[] DoorWords = { "Door", "Gate", "Portcullis" };
    private static readonly string[] SwitchWords = { "Lever", "Switch", "Pressure Plate", "Button", "Pull Chain" };

    public static InteractionKind Classify(WorldObject o)
    {
        var d = o.DescriptionFlags;
        if (o.IsPlayer || (d & ObjectDescriptionFlags.Player) != 0) return InteractionKind.Player;
        if ((d & ObjectDescriptionFlags.Door) != 0) return InteractionKind.Door;
        if ((d & ObjectDescriptionFlags.Portal) != 0 || (o.Type & ItemType.Portal) != 0) return InteractionKind.Portal;
        if ((d & ObjectDescriptionFlags.LifeStone) != 0 || (o.Type & ItemType.LifeStone) != 0) return InteractionKind.LifeStone;
        if ((d & ObjectDescriptionFlags.Vendor) != 0) return InteractionKind.Vendor;
        if ((d & ObjectDescriptionFlags.Corpse) != 0) return InteractionKind.Corpse;
        if (o.IsCreature) return (d & ObjectDescriptionFlags.Attackable) != 0 ? InteractionKind.Creature : InteractionKind.Npc;
        if ((o.Type & ItemType.Container) != 0) return InteractionKind.Container;
        if (NameHas(o.Name, DoorWords)) return InteractionKind.Door;
        if (NameHas(o.Name, SwitchWords)) return InteractionKind.Switch;
        return InteractionKind.Item;
    }

    /// <summary>True for doors, gates and portcullises (by the Door flag, or by name when the flag is missing).</summary>
    public static bool IsDoor(WorldObject o) => Classify(o) == InteractionKind.Door;

    /// <summary>
    /// Open or closed from the door's held motion (On/Off), else from its physics (open doors are
    /// ethereal); Locked when closed and the server has said so.
    /// </summary>
    public static DoorState GetDoorState(WorldObject door, MotionState? motion)
    {
        bool? open = motion?.ForwardCommand switch
        {
            DoorOpenMotion => true,
            DoorClosedMotion => false,
            _ => null,
        };
        open ??= door.IsEthereal;
        if (open == true) return DoorState.Open;
        return door.IsLocked == true ? DoorState.Locked : DoorState.Closed;
    }

    /// <summary>False only when the server marked the object unusable.</summary>
    public static bool CanUse(WorldObject o) => o.Usable != Usable.No && Classify(o) is not (InteractionKind.Player or InteractionKind.None);

    /// <summary>Something lying in the world that can be taken: not fixed in place, and not a being, door, portal or corpse.</summary>
    public static bool CanPickUp(WorldObject o) =>
        o.IsInWorld && (o.DescriptionFlags & ObjectDescriptionFlags.Stuck) == 0 && Classify(o) is (InteractionKind.Item or InteractionKind.Container);

    /// <summary>
    /// Using it means taking it, as in the retail client: the server does nothing with a Use for an
    /// item on the ground. A pack on the ground is opened instead (the pick-up key takes it).
    /// </summary>
    public static bool UsePicksUp(WorldObject o) => CanPickUp(o) && Classify(o) == InteractionKind.Item;

    /// <summary>The line the target frame shows: what R (or a double-click) would do.</summary>
    public static string UseHint(WorldObject o, MotionState? motion)
    {
        if (UsePicksUp(o)) return "F: Pick up";
        if (!CanUse(o)) return "";
        return Classify(o) switch
        {
            InteractionKind.Door => GetDoorState(o, motion) switch
            {
                DoorState.Open => "Open  -  R: Close",
                DoorState.Locked => "Locked  -  /usekey",
                _ => "Closed  -  R: Open",
            },
            InteractionKind.Portal => "R: Enter portal",
            InteractionKind.LifeStone => "R: Attune",
            InteractionKind.Vendor or InteractionKind.Npc => "R: Talk",
            InteractionKind.Container or InteractionKind.Corpse => "R: Open",
            InteractionKind.Switch => "R: Pull",
            InteractionKind.Creature => "",
            _ => "R: Use",
        };
    }

    /// <summary>How close the player should be to use <paramref name="o"/> (its use radius plus a little reach).</summary>
    public static float UseDistance(WorldObject o) => (o.UseRadius > 0 ? o.UseRadius : DefaultUseRadius) + 1f;

    /// <summary>
    /// The key or lockpick to use on a lock: something the player carries (in the pack or a
    /// side pack). Keys come first, as they never fail; then lockpicks.
    /// </summary>
    public static WorldObject? FindUnlocker(IEnumerable<WorldObject> objects, uint playerGuid)
    {
        var all = objects.ToList();
        var packs = all.Where(o => o.ContainerId == playerGuid && (o.Type & ItemType.Container) != 0).Select(o => o.Guid).ToHashSet();
        bool Carried(WorldObject o) => o.ContainerId == playerGuid || packs.Contains(o.ContainerId);

        var carried = all.Where(Carried).ToList();
        return carried.FirstOrDefault(IsKey) ?? carried.FirstOrDefault(IsLockpick);
    }

    public static bool IsKey(WorldObject o) => (o.Type & ItemType.Key) != 0 && !IsLockpick(o);

    public static bool IsLockpick(WorldObject o) =>
        (o.DescriptionFlags & ObjectDescriptionFlags.Lockpick) != 0 || o.Name.Contains("Lockpick", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Learns from what the server says after a use: "The Door is locked!" marks the object last
    /// used as locked; "...has been unlocked" or "...It is now unlocked" marks the object a key or
    /// lockpick was last used on as unlocked. Returns the object that changed, or null.
    /// </summary>
    public static WorldObject? ApplyFeedback(string text, WorldObject? lastUsed, WorldObject? lastUnlockTarget)
    {
        if (text.Contains("is locked", StringComparison.OrdinalIgnoreCase) && lastUsed is not null && lastUsed.IsLocked != true)
        {
            lastUsed.IsLocked = true;
            return lastUsed;
        }
        if ((text.Contains("has been unlocked", StringComparison.OrdinalIgnoreCase) || text.Contains("now unlocked", StringComparison.OrdinalIgnoreCase))
            && lastUnlockTarget is not null && lastUnlockTarget.IsLocked != false)
        {
            lastUnlockTarget.IsLocked = false;
            return lastUnlockTarget;
        }
        return null;
    }

    /// <summary>The Locked boolean property (PropertyBool 3), sent when a lock changes.</summary>
    public const uint PropertyLocked = 3;

    private static bool NameHas(string name, string[] words) =>
        words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
}
