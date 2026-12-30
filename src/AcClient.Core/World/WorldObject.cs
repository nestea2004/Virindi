using AcClient.Core.World.Appearance;

namespace AcClient.Core.World;

/// <summary>Coarse object categories (the server's ItemType bits), enough to choose how to draw something.</summary>
[Flags]
public enum ItemType : uint
{
    None = 0, MeleeWeapon = 0x1, Armor = 0x2, Clothing = 0x4, Jewelry = 0x8, Creature = 0x10, Food = 0x20,
    Money = 0x40, Misc = 0x80, MissileWeapon = 0x100, Container = 0x200, Useless = 0x400, Gem = 0x800,
    SpellComponents = 0x1000, Writable = 0x2000, Key = 0x4000, Caster = 0x8000, Portal = 0x10000,
    Lockable = 0x20000, PromissoryNote = 0x40000, ManaStone = 0x80000, Service = 0x100000,
    MagicWieldable = 0x200000, CraftCookingBase = 0x400000, CraftAlchemyBase = 0x800000,
    CraftFletchingBase = 0x2000000, CraftAlchemyIntermediate = 0x4000000, CraftFletchingIntermediate = 0x8000000,
    LifeStone = 0x10000000, TinkeringTool = 0x20000000, TinkeringMaterial = 0x40000000, Gameboard = 0x80000000,
}

/// <summary>Something the server has told us about. Only the fields the client uses so far.</summary>
public sealed class WorldObject
{
    public WorldObject(uint guid) => Guid = guid;

    public uint Guid { get; }
    public string Name { get; set; } = "";
    public ItemType Type { get; set; }
    public uint SetupId { get; set; }
    public uint WeenieClassId { get; set; }
    public float Scale { get; set; } = 1f;

    /// <summary>Motion table (0x09…) from the physics description; 0 means use the Setup's default.</summary>
    public uint MotionTableId { get; set; }

    /// <summary>
    /// The Setup placement the server put the object in (PhysicsDesc "AnimationFrame"): which of
    /// the Setup's part layouts to draw it with when it has no motion. Null: the default layout.
    /// </summary>
    public uint? PlacementId { get; set; }

    /// <summary>
    /// World velocity (AC axes, m/s) from the physics description or the latest position update:
    /// how a projectile flies between the server's (rare) position updates. Zero for things at rest.
    /// </summary>
    public System.Numerics.Vector3 Velocity { get; set; }

    /// <summary>
    /// The velocity to carry it along at between server updates. Only missiles fall: anything else
    /// sent with a downward velocity is settling on the ground, where the server's position already
    /// has it, and following that would sink it through the floor.
    /// </summary>
    public System.Numerics.Vector3 FlightVelocity =>
        IsCreature || IsPlayer ? default :
        Velocity.Z < 0 && (PhysicsState & Interaction.PhysicsState.Missile) == 0 ? Velocity with { Z = 0 } : Velocity;

    /// <summary>Thrown rocks and arrows may be marked stuck or static. Server impacts
    /// determine their hits. They must never become solid terrain under the local capsule.</summary>
    public bool IsProjectile => (PhysicsState & Interaction.PhysicsState.Missile) != 0
        || (!IsCreature && !IsPlayer && !IsDoor && FlightVelocity != default);

    /// <summary>How see-through the server made it: 0 solid to 1 invisible.</summary>
    public float Translucency { get; set; }

    /// <summary>Spin about a world axis (AC axes, radians a second), from the physics description or a vector update.</summary>
    public System.Numerics.Vector3 Omega { get; set; }

    /// <summary>Physics script table (0x34…) from the physics description; 0 means use the Setup's default.</summary>
    public uint PhysicsScriptTableId { get; set; }

    /// <summary>The script type (PlayScript enum) the object plays while it exists, resolved through its script table; 0 for none.</summary>
    public uint DefaultScriptType { get; set; }
    public float DefaultScriptIntensity { get; set; } = 1f;

    /// <summary>Sound table (0x20…) from the physics description; 0 means use the Setup's default.</summary>
    public uint SoundTableId { get; set; }

    /// <summary>Palette, texture and part changes from CreateObject / ObjDescEvent.</summary>
    public ObjDesc Appearance { get; set; } = ObjDesc.Empty;

    /// <summary>
    /// Null for objects that are not in the world (in a pack, wielded). Set on the network thread and read
    /// on others: it is swapped as a whole, so a reader never sees half of one place and half of another.
    /// </summary>
    public Position? Position
    {
        get => _position?.At;
        set => _position = value is { } at ? new Place(at) : null;
    }
    private sealed record Place(Position At);
    private volatile Place? _position;

    /// <summary>The guid of the container or wielder holding this object, if any.</summary>
    public uint ContainerId { get; set; }
    public uint WielderId { get; set; }

    /// <summary>
    /// Where a held item is drawn on its holder (1 right hand, 2 left hand, 3 shield, ...), from
    /// CreateObject's parent or ParentEvent; 0 when it is not drawn in a hand.
    /// </summary>
    public uint ParentLocation { get; set; }

    /// <summary>True for an item drawn in someone's hand: a held weapon or shield.</summary>
    public bool IsHeldInHand => ParentLocation != 0 && WielderId != 0 && ContainerId == 0;

    /// <summary>Physics state bits from CreateObject, kept current by SetState (doors turn Ethereal while open).</summary>
    public Interaction.PhysicsState PhysicsState { get; set; }

    /// <summary>The weenie header's description flags (Door, Portal, LifeStone, Vendor, Lockpick…).</summary>
    public Interaction.ObjectDescriptionFlags DescriptionFlags { get; set; }

    /// <summary>How the object may be used; <see cref="Interaction.Usable.Undefined"/> when the server did not say.</summary>
    public Interaction.Usable Usable { get; set; }

    /// <summary>How close you must be to use it, in metres; 0 when the server did not say.</summary>
    public float UseRadius { get; set; }

    /// <summary>For things used on other things (keys, lockpicks): the ItemType bits a target may have.</summary>
    public ItemType TargetType { get; set; }

    /// <summary>Whether it is locked, once the server has told us (a "locked" refusal, an unlock, a Locked property update).</summary>
    public bool? IsLocked { get; set; }

    public bool IsEthereal => (PhysicsState & Interaction.PhysicsState.Ethereal) != 0;
    public bool IsDoor => (DescriptionFlags & Interaction.ObjectDescriptionFlags.Door) != 0;

    public bool IsPlayer => Guid is >= 0x50000000 and < 0x60000000;
    public bool IsCreature => (Type & ItemType.Creature) != 0;
    public bool IsInWorld => Position is not null && ContainerId == 0 && WielderId == 0;

    /// <summary>Armor or clothing nobody wears or holds: drawn with its inside, which the dats leave out (an open helm is see-through otherwise).</summary>
    public bool IsLooseWear => (Type & (ItemType.Armor | ItemType.Clothing)) != 0 && ContainerId == 0 && WielderId == 0;

    /// <summary>Item fields from the weenie header (icon, stack, value, burden, slots...), kept current by updates.</summary>
    public Inventory.ItemDetails Details { get; } = new();

    /// <summary>
    /// The server described the object anew (an Aetheria's sigil revealed, an item tinkered or
    /// tailored): takes over what it is, but not where it is or what it is doing, which have their own messages.
    /// </summary>
    public void Redescribe(WorldObject newer)
    {
        Name = newer.Name;
        WeenieClassId = newer.WeenieClassId;
        Type = newer.Type;
        DescriptionFlags = newer.DescriptionFlags;
        Usable = newer.Usable;
        UseRadius = newer.UseRadius;
        TargetType = newer.TargetType;
        Appearance = newer.Appearance;
        Details.CopyFrom(newer.Details);
    }

    public override string ToString() => $"{Name} (0x{Guid:X8})";
}
