using AcClient.Core.Dat.Spells;
using AcClient.Core.World;

namespace AcClient.Core.Automation;

/// <summary>What the combat module needs of the game beyond the shared host.</summary>
public partial interface IBotHost
{
    /// <summary>The player's current stance as a motion command (0x8000003D NonCombat, 0x80000049 Magic, 0x800000E8 BowNoAmmo, ...).</summary>
    uint CombatStance { get; }

    /// <summary>Everything the player carries or wields (packs included).</summary>
    IReadOnlyList<WorldObject> CombatCarried { get; }

    /// <summary>
    /// What the player wears or wields in any of <paramref name="slot"/>'s slots, from the
    /// server's equipped list (an item's own wielded-location field can be missing for what was
    /// already worn at login).
    /// </summary>
    WorldObject? CombatEquippedAt(World.Inventory.EquipMask slot);

    /// <summary>True when the server's equipped list has the item (worn or wielded).</summary>
    bool CombatIsEquipped(uint guid);

    /// <summary>The spell table from the dats (names, schools, levels, families), or null when it is not available.</summary>
    IReadOnlyDictionary<uint, SpellInfo>? CombatSpellTable { get; }

    /// <summary>
    /// True when nothing solid (a wall, a closed door) is between the player and
    /// <paramref name="target"/>: an arrow or spell would reach it. True when it can't be told.
    /// </summary>
    bool InSight(WorldObject target) => true;
}

public sealed partial class GameClientBotHost
{
    /// <summary>The 3D world's line-of-sight test, set by the world screen (null: everything counts as in sight).</summary>
    public Func<WorldObject, bool>? SightTest { get; set; }

    public bool InSight(WorldObject target) => SightTest?.Invoke(target) ?? true;

    public uint CombatStance
    {
        get
        {
            try
            {
                return Client.PlayerGuid is { } me && Client.Motions.TryGetValue(me, out var m) ? m.Stance : Combat.CombatStances.NonCombat;
            }
            catch (InvalidOperationException) { return Combat.CombatStances.NonCombat; } // written on the network thread mid-read
        }
    }

    public IReadOnlyList<WorldObject> CombatCarried => Client.Inventory.AllCarried();

    public WorldObject? CombatEquippedAt(World.Inventory.EquipMask slot) => Client.Inventory.EquippedAt(slot);

    public bool CombatIsEquipped(uint guid) => Client.Inventory.Equipped.Any(e => e.Item.Guid == guid);

    /// <summary>Given by the client side once the dats are open (the LifeTank combat page does it).</summary>
    public IReadOnlyDictionary<uint, SpellInfo>? CombatSpellTable { get; set; }
}
