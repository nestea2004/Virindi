using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

public class MaxedItemsTests
{
    private readonly MaxedItems _maxed = new();
    private readonly Dictionary<uint, ItemAppraisal> _known = new();

    private static WorldObject Item(uint guid, EquipMask goes, bool worn = false)
    {
        var o = new WorldObject(guid);
        o.Details.ValidLocations = goes;
        if (worn) o.Details.CurrentWieldedLocation = goes;
        return o;
    }

    private void Knows(uint guid, long xp, int max = 5)
    {
        var a = new ItemAppraisal { Guid = guid, Success = true };
        if (max > 0) (a.Ints[Prop.Int.ItemMaxLevel], a.Int64s[ItemLevel.BaseXp], a.Int64s[ItemLevel.TotalXp]) = (max, 1000, xp);
        _known[guid] = a;
    }

    private (bool Changed, uint Ask) At(double now, params WorldObject[] items) =>
        (_maxed.Update(items, g => _known.GetValueOrDefault(g), now, out uint ask), ask);

    [Fact]
    public void Asks_worn_then_levelling_then_other_gear_and_never_about_the_rest()
    {
        WorldObject[] all = [Item(1, EquipMask.None), Item(2, EquipMask.MeleeWeapon), Item(3, EquipMask.Cloak), Item(4, EquipMask.SigilOne, worn: true), Item(5, EquipMask.MissileAmmo)];
        Assert.Equal(new uint[] { 4, 3, 2, 0 }, new[] { 0.0, 0.5, 1, 1.5 }.Select(t => At(t, all).Ask));
        // No answer: twice more, then it gives up.
        Assert.Equal(4u, At(31, all).Ask);
        Assert.Equal(4u, At(62, Item(4, EquipMask.SigilOne, worn: true)).Ask);
        Assert.Equal(0u, At(200, Item(4, EquipMask.SigilOne, worn: true)).Ask);
    }

    [Fact]
    public void Marks_at_the_maximum_and_remembers()
    {
        var cloak = Item(3, EquipMask.Cloak, worn: true);
        At(0, cloak);
        Knows(3, 30_999);
        Assert.Equal((false, 0u), At(1, cloak));
        Assert.False(_maxed.Has(3));
        Assert.Equal(3u, At(61, cloak).Ask); // still earning: look again
        Knows(3, 31_000);
        Assert.Equal((true, 0u), At(62, cloak));
        Assert.True(_maxed.Has(3));
        _known.Clear(); // taken off: the client forgets the appraisal
        Assert.Equal((false, 0u), At(500, cloak));
        Assert.True(_maxed.Has(3));
    }

    [Fact]
    public void Things_without_levels_get_no_mark()
    {
        var sword = Item(2, EquipMask.MeleeWeapon, worn: true);
        Knows(2, 0, max: 0);
        Assert.Equal((false, 0u), At(0, sword));
        Assert.False(_maxed.Has(2));
    }
}
