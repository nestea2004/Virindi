namespace AcClient.Core.World.Interaction;

/// <summary>An object's physics state bits (CreateObject, SetState). Doors turn <see cref="Ethereal"/> on while open.</summary>
[Flags]
public enum PhysicsState : uint
{
    None = 0,
    Static = 0x1,
    Ethereal = 0x4,
    ReportCollisions = 0x8,
    IgnoreCollisions = 0x10,
    NoDraw = 0x20,
    Missile = 0x40,
    Pushable = 0x80,
    AlignPath = 0x100,
    PathClipped = 0x200,
    Gravity = 0x400,
    LightingOn = 0x800,
    ParticleEmitter = 0x1000,
    Hidden = 0x4000,
    ScriptedCollision = 0x8000,
    HasPhysicsBsp = 0x10000,
    Inelastic = 0x20000,
    HasDefaultAnim = 0x40000,
    HasDefaultScript = 0x80000,
    Cloaked = 0x100000,
    ReportCollisionsAsEnvironment = 0x200000,
    EdgeSlide = 0x400000,
    Sledding = 0x800000,
    Frozen = 0x1000000,
}

/// <summary>What kind of thing an object is, as the weenie header's description flags say.</summary>
[Flags]
public enum ObjectDescriptionFlags : uint
{
    None = 0,
    Openable = 0x1,
    Inscribable = 0x2,
    Stuck = 0x4,
    Player = 0x8,
    Attackable = 0x10,
    PlayerKiller = 0x20,
    HiddenAdmin = 0x40,
    UiHidden = 0x80,
    Book = 0x100,
    Vendor = 0x200,
    PkSwitch = 0x400,
    NpkSwitch = 0x800,
    Door = 0x1000,
    Corpse = 0x2000,
    LifeStone = 0x4000,
    Food = 0x8000,
    Healer = 0x10000,
    Lockpick = 0x20000,
    Portal = 0x40000,
    Admin = 0x100000,
    FreePkStatus = 0x200000,
    ImmuneCellRestrictions = 0x400000,
    RequiresPackSlot = 0x800000,
    Retained = 0x1000000,
    PkLiteStatus = 0x2000000,
    IncludesSecondHeader = 0x4000000,
    BindStone = 0x8000000,
    VolatileRare = 0x10000000,
    WieldOnUse = 0x20000000,
    WieldLeft = 0x40000000,
}

/// <summary>
/// How an object may be used (ItemUseable). The low 16 bits say where the object itself must
/// be; for things used on something else, the high 16 bits say where the target may be.
/// </summary>
[Flags]
public enum Usable : uint
{
    Undefined = 0,
    No = 0x1,
    Self = 0x2,
    Wielded = 0x4,
    Contained = 0x8,
    Viewed = 0x10,
    Remote = 0x20,
    NeverWalk = 0x40,
    ObjSelf = 0x80,
}

/// <summary>Which optional fields follow the fixed part of an ObjectCreate's weenie header.</summary>
[Flags]
internal enum WeenieHeaderFlags : uint
{
    PluralName = 0x1, ItemsCapacity = 0x2, ContainersCapacity = 0x4, Value = 0x8, Usable = 0x10,
    UseRadius = 0x20, Monarch = 0x40, UiEffects = 0x80, AmmoType = 0x100, CombatUse = 0x200,
    Structure = 0x400, MaxStructure = 0x800, StackSize = 0x1000, MaxStackSize = 0x2000, Container = 0x4000,
    Wielder = 0x8000, ValidLocations = 0x10000, CurrentlyWieldedLocation = 0x20000, Priority = 0x40000,
    TargetType = 0x80000, RadarBlipColor = 0x100000, Burden = 0x200000, Spell = 0x400000,
    RadarBehavior = 0x800000, Workmanship = 0x1000000, HouseOwner = 0x2000000,
}
