using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Options;

/// <summary>What the character carries (LifeTank's g_Objects.Items.Inv), counted for the safety checks and the HUD.</summary>
public static class CarriedItems
{
    /// <summary>Items in the main pack, in side packs, or worn/wielded.</summary>
    public static List<WorldObject> All(IBotHost host)
    {
        if (host.PlayerGuid is not { } me) return new();
        var objects = host.Objects;
        var packs = objects.Where(o => o.ContainerId == me && (o.Details.ItemsCapacity ?? 0) > 0).Select(o => o.Guid).ToHashSet();
        return objects.Where(o => o.Guid != me && (o.ContainerId == me || o.WielderId == me || (o.ContainerId != 0 && packs.Contains(o.ContainerId)))).ToList();
    }

    /// <summary>How many of the items whose name contains <paramref name="name"/> (stacks counted in full).</summary>
    public static int Count(IBotHost host, string name) => Count(All(host), name);

    public static int Count(IEnumerable<WorldObject> items, string name) =>
        string.IsNullOrWhiteSpace(name) ? 0
            : items.Where(o => o.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase)).Sum(Stack);

    /// <summary>Arrows, bolts and darts carried or loaded (anything that goes in the ammo slot).</summary>
    public static int Ammo(IEnumerable<WorldObject> items) =>
        items.Where(o => (o.Details.ValidLocations & EquipMask.MissileAmmo) != 0).Sum(Stack);

    /// <summary>Pyreals carried (the coins, by stack).</summary>
    public static int Pyreals(IEnumerable<WorldObject> items) =>
        items.Where(o => o.Name.Equals("Pyreal", StringComparison.OrdinalIgnoreCase) || o.Name.Equals("Pyreals", StringComparison.OrdinalIgnoreCase)).Sum(Stack);

    private static int Stack(WorldObject o) => Math.Max(1, o.Details.StackSize ?? 1);
}
