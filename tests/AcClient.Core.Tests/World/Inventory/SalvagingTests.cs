using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.World.Inventory;

public class SalvagingTests
{
    private static WorldObject Item(string name, uint material = 75, float? work = 6, ItemType type = ItemType.MeleeWeapon, ushort? units = null)
    {
        var o = new WorldObject(0x80000001) { Name = name, Type = type };
        o.Details.MaterialType = material;
        o.Details.Workmanship = work;
        o.Details.Structure = units;
        return o;
    }

    [Fact]
    public void Carried_items_with_a_material_and_workmanship_may_be_salvaged()
    {
        Assert.Null(Salvaging.Refusal(Item("Bow"), carried: true));
        Assert.NotNull(Salvaging.Refusal(Item("Bow"), carried: false));
        Assert.NotNull(Salvaging.Refusal(Item("Quest Bow", material: 0), carried: true));
        Assert.NotNull(Salvaging.Refusal(Item("Odd Bow", work: null), carried: true));
        var worn = Item("Bow");
        worn.Details.CurrentWieldedLocation = EquipMask.MissileWeapon;
        Assert.NotNull(Salvaging.Refusal(worn, carried: true));
        Assert.Null(Salvaging.Refusal(Item("Salvage", type: ItemType.TinkeringMaterial, units: 60), carried: true));
        Assert.NotNull(Salvaging.Refusal(Item("Salvage", type: ItemType.TinkeringMaterial, units: 100), carried: true));
    }

    [Fact]
    public void The_summary_groups_by_material()
    {
        string oak = AppraisalText.MaterialName(75);
        var line = Assert.Single(Salvaging.Summary([Item("Bow", work: 5), Item("Staff", work: 7), Item("Salvage", work: 6.5f, type: ItemType.TinkeringMaterial, units: 45)]));
        Assert.Equal($"{oak}: 2 items, 1 bag (45 units), workmanship 5 to 7", line);
    }

    [Fact]
    public void The_result_reads_as_retail_worded_it()
    {
        var w = new PacketWriter().Write(40u).Write(0).Write(1).Write(75u).Write(6.5).Write(12u).Write(25);
        var r = new PacketReader(w.ToArray());
        var lines = Salvaging.ReadResult(ref r);
        Assert.Equal($"You obtain 12 {AppraisalText.MaterialName(75)} (ws 6.50) using your knowledge of Salvaging.", lines[0]);
        Assert.Equal(2, lines.Count);
        Assert.Equal(0, r.Rest.Length);
    }

    [Fact]
    public void Inscribing_needs_an_inscribable_item_you_carry_that_nobody_else_signed()
    {
        var item = Item("Bow");
        var a = new ItemAppraisal { Guid = item.Guid, Success = true };
        Assert.False(Inscribing.May(item, a, true, "Me"));
        item.Details.DescriptionFlags = 0x2;
        Assert.True(Inscribing.May(item, a, true, "Me"));
        Assert.False(Inscribing.May(item, a, false, "Me"));
        a.Strings[Prop.Str.ScribeName] = "Someone";
        Assert.False(Inscribing.May(item, a, true, "Me"));
        a.Strings[Prop.Str.ScribeName] = "Me";
        Assert.True(Inscribing.May(item, a, true, "Me"));
        Assert.Equal("a\nb", Inscribing.Clean(" a\r\nb "));
        Assert.Equal(Inscribing.MaxLength, Inscribing.Clean(new string('x', 999)).Length);
    }

    [Fact]
    public void Ratings_show_on_the_info_tab_without_the_zeroes()
    {
        var a = new ItemAppraisal { Guid = 1, Success = true };
        a.Ints[Prop.Int.DamageRating] = 12;
        a.Ints[Prop.Int.CritRating] = 0;
        a.Ints[331] = -3;
        var ratings = CreatureSheet.Ratings(a);
        Assert.Equal([("Damage", 12), ("Nether resistance", -3)], ratings);
        var lines = CharacterInfo.Paragraphs(new CharacterStats(), TimeZoneInfo.Utc, ratings: ratings).SelectMany(p => p).ToList();
        Assert.Contains("Damage: +12", lines);
        Assert.Contains("Nether resistance: -3", lines);
    }
}
