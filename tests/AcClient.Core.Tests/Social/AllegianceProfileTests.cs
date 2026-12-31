using AcClient.Core.Net;
using AcClient.Core.World.Social;
using Xunit;

namespace AcClient.Core.Tests.Social;

/// <summary>The allegiance-wide parts of AllegianceUpdate: officers, their titles, the message of the day, lock and hometown.</summary>
public class AllegianceProfileTests
{
    private const uint Monarch = 0x50000001, Me = 0x50000002, Officer = 0x50000009;

    private static void Member(PacketWriter w, uint guid, string name, bool online)
    {
        w.Write(guid).Write(0u).Write(0u).Write(online ? 0x9u : 0x8u); // cached, tithed, flags (online, has level)
        w.Write((byte)1).Write((byte)1).Write((ushort)3).Write(200u);   // gender, heritage, rank, level
        w.Write((ushort)10).Write((ushort)20).Write(0UL).WriteString16L(name);
    }

    private static Allegiance Read(string motd, string setBy, uint hometown, bool locked, params string[] titles)
    {
        var r = new PacketReader(Bytes(4u, motd, setBy, hometown, locked, titles)); // the rank first
        return Allegiance.Read(ref r, Me);
    }

    private static byte[] Bytes(uint first, string motd, string setBy, uint hometown, bool locked, params string[] titles)
    {
        var w = new PacketWriter();
        w.Write(first).Write(12u).Write(3u);                               // members, followers
        w.Write((ushort)2).Write((ushort)0x0B).Write((ushort)2).Write((ushort)16); // records, version, officers, buckets
        w.Write(Officer).Write(3u).Write(Me).Write(1u);
        w.Write(titles.Length);
        foreach (string t in titles) w.WriteString16L(t);
        w.Write(0u).Write(0u).Write(0u).Write(0u);
        w.WriteString16L(motd).WriteString16L(setBy);
        w.Write(0u).Write(hometown);
        for (int i = 0; i < 7; i++) w.Write(0f);
        w.WriteString16L("The Order").Write(0u).Write(locked ? 1u : 0u).Write(0);
        Member(w, Monarch, "King", true);
        w.Write(Monarch);
        Member(w, Me, "Me", true);
        return w.ToArray();
    }

    [Fact]
    public void Reads_officers_motd_lock_and_hometown()
    {
        var a = Read("Hunt at dusk", "King", 0xA9B40019, true);
        Assert.Equal("Hunt at dusk", a.Motd);
        Assert.Equal("King", a.MotdSetBy);
        Assert.True(a.Locked);
        Assert.Equal(0xA9B40019u, a.HometownCell);
        Assert.Equal(3u, a.OfficerLevel(Officer));
        Assert.Equal(1u, a.OfficerLevel(Me));
        Assert.Equal(0u, a.OfficerLevel(Monarch));
        Assert.Equal("Me", a.Self!.Name);
        Assert.Equal("The Order", a.Name);
    }

    [Fact]
    public void The_answer_to_allegiance_info_describes_the_member_asked_about()
    {
        var r = new PacketReader(Bytes(Me, "", "", 0, false)); // the member first, no rank
        var a = Allegiance.ReadInfo(ref r);
        Assert.Equal(0, r.Remaining);
        Assert.Equal("Allegiance information for Me (online):\n  Level 200, rank 3, loyalty 10, leadership 20\n"
            + "  Monarch: King (online)\n  Patron: King (online)\n  No vassals", a.Describe());
        r = new PacketReader(Bytes(Monarch, "", "", 0, false));
        Assert.EndsWith("  Monarch of the allegiance\n  Vassals (1): Me (online)", Allegiance.ReadInfo(ref r).Describe());
    }

    [Fact]
    public void Officer_titles_fall_back_to_acs_names()
    {
        var plain = Read("", "", 0, false);
        Assert.Equal("Speaker", plain.OfficerTitle(1));
        Assert.Equal("Castellan", plain.OfficerTitle(3));
        var named = Read("", "", 0, false, "Herald", "", "Warden");
        Assert.Equal("Herald", named.OfficerTitle(1));
        Assert.Equal("Seneschal", named.OfficerTitle(2));
        Assert.Equal("Warden", named.OfficerTitle(3));
    }

    [Fact]
    public void Online_changes_keep_the_profile()
    {
        var a = Read("Hi", "King", 0, true).WithOnline(Monarch, false);
        Assert.Equal("Hi", a.Motd);
        Assert.True(a.Locked);
        Assert.False(a.Monarch!.Online);
    }
}
