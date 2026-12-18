using AcClient.Core.Net;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Tests.Appraisal;

/// <summary>Appraisals of people and creatures, built the way ACE writes them.</summary>
public class CreatureSheetTests
{
    private static ItemAppraisal Build((uint, int)[] ints, (uint, string)[] strings, bool attributes = true)
    {
        var w = new PacketWriter();
        w.Write(0x50000002u).Write((uint)(AppraisalFlags.IntStats | AppraisalFlags.StringStats | AppraisalFlags.CreatureProfile)).Write(attributes ? 1u : 0u);
        w.Write((ushort)ints.Length).Write((ushort)16);
        foreach (var (k, v) in ints) w.Write(k).Write(v);
        w.Write((ushort)strings.Length).Write((ushort)8);
        foreach (var (k, v) in strings) w.Write(k).WriteString16L(v);
        w.Write(attributes ? 0x8u : 0u).Write(120u).Write(150u);
        if (attributes) for (uint i = 0; i < 10; i++) w.Write(100 + i);
        var r = new PacketReader(w.ToArray());
        return ItemAppraisal.Read(ref r);
    }

    [Fact]
    public void Player_summary_names_allegiance_patron_and_fellowship()
    {
        var a = Build(
            new (uint, int)[] { (CreatureSheet.Ids.Level, 275), (CreatureSheet.Ids.HeritageGroup, 1), (CreatureSheet.Ids.Gender, 1), (CreatureSheet.Ids.AllegianceRank, 8) },
            new (uint, string)[] { (CreatureSheet.Ids.AllegianceName, "The Silver Thorn"), (CreatureSheet.Ids.MonarchsTitle, "High King Aldren"),
                (CreatureSheet.Ids.PatronsTitle, "Knight Kessa"), (CreatureSheet.Ids.Fellowship, "Crypt Runners") });
        Assert.Equal("+Aerin, Level 275 Male Aluvian, Allegiance: The Silver Thorn, Monarch: High King Aldren, Patron: Knight Kessa, Fellowship: Crypt Runners",
            CreatureSheet.Summary(a, "+Aerin", player: true));
        Assert.Equal(new uint[] { 100, 101, 102, 103, 104, 105, 106, 107, 108, 109 }, a.Creature!.Attributes);
    }

    [Fact]
    public void Player_with_no_allegiance_or_fellowship_says_so()
    {
        var a = Build(new (uint, int)[] { (CreatureSheet.Ids.Level, 12), (CreatureSheet.Ids.HeritageGroup, 3) }, Array.Empty<(uint, string)>());
        Assert.Equal("Bob, Level 12 Sho, No allegiance, No fellowship", CreatureSheet.Summary(a, "Bob", player: true));
        Assert.Equal("Not in a fellowship", CreatureSheet.Fellowship(a));
    }

    [Fact]
    public void Monarch_shows_followers_and_npc_shows_health()
    {
        var monarch = Build(new (uint, int)[] { (CreatureSheet.Ids.AllegianceFollowers, 211), (CreatureSheet.Ids.AllegianceRank, 9) },
            new (uint, string)[] { (CreatureSheet.Ids.AllegianceName, "The Silver Thorn") });
        var rows = CreatureSheet.Allegiance(monarch, "+Aerin");
        Assert.Contains(("Monarch", "+Aerin"), rows);
        Assert.Contains(("Allegiance", "The Silver Thorn"), rows);
        var unnamed = Build(new (uint, int)[] { (CreatureSheet.Ids.AllegianceFollowers, 5) }, new (uint, string)[] { (CreatureSheet.Ids.AllegianceName, "+Aerin") });
        Assert.DoesNotContain(CreatureSheet.Allegiance(unnamed, "+Aerin"), r => r.Label == "Allegiance");
        Assert.Contains(("Followers", "211"), rows);

        var npc = Build(new (uint, int)[] { (CreatureSheet.Ids.Level, 50) }, new (uint, string)[] { (CreatureSheet.Ids.LongDesc, "A dwarf.") }, attributes: false);
        Assert.Equal("Ulgrim, Level 50, Health 120/150", CreatureSheet.Summary(npc, "Ulgrim", player: false));
        Assert.Equal("A dwarf.", CreatureSheet.Description(npc));
        Assert.Null(npc.Creature!.Attributes);
    }
}
