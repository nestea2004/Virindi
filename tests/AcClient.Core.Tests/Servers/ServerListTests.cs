using AcClient.Core.Servers;
using Xunit;

namespace AcClient.Core.Tests.Servers;

public class ServerListTests
{
    private const string Sample = """
        <?xml version="1.0" encoding="utf-8"?>
        <ArrayOfServerItem>
          <ServerItem>
            <id>a</id><name>Zeta Realm</name><description>Zed.</description><emu>ACE</emu>
            <server_host>zeta.example.org</server_host><server_port>9000</server_port>
            <type>PvP</type><status>Stable</status><website_url>zeta.example.org</website_url><discord_url></discord_url>
          </ServerItem>
          <ServerItem>
            <id>b</id><name>Alpha Shard</name><description>First.</description><emu>GDL</emu>
            <server_host>alpha.example.org</server_host><server_port>9050</server_port>
            <type>PvE</type><status>Development</status><website_url>WIP</website_url>
          </ServerItem>
          <ServerItem>
            <id>c</id><name>No Port</name><server_host>bad.example.org</server_host><server_port>none</server_port>
          </ServerItem>
          <ServerItem>
            <id>d</id><name>Zeta again</name><server_host>ZETA.example.org</server_host><server_port>9000</server_port>
          </ServerItem>
        </ArrayOfServerItem>
        """;

    [Fact]
    public void Parses_entries_skips_bad_and_duplicate_ones_and_sorts_by_name()
    {
        var list = ServerList.Parse(Sample);
        Assert.Equal(["Alpha Shard", "Zeta Realm"], list.Select(s => s.Name));
        var zeta = list[1];
        Assert.Equal("zeta.example.org", zeta.Host);
        Assert.Equal(9000, zeta.Port);
        Assert.True(zeta.IsPvP);
        Assert.Equal("ACE", zeta.Emulator);
        Assert.Equal("", zeta.Discord);
        Assert.Equal("Development", list[0].Status);
    }

    [Theory]
    [InlineData("http://www.example.com", "http://www.example.com")]
    [InlineData("gdleac.com", "https://gdleac.com/")]
    [InlineData("WIP", "")]
    [InlineData("", "")]
    public void Links_are_made_openable_or_dropped(string value, string expected) => Assert.Equal(expected, ServerList.LinkFor(value));

    [Fact]
    public void Favourites_star_add_custom_and_round_trip()
    {
        var list = ServerList.Parse(Sample);
        var f = new ServerFavorites();
        Assert.True(f.Toggle(list[1]));
        Assert.True(f.AddCustom("My box", "my-server.example.net", 9000, "PvE"));
        Assert.False(f.AddCustom("Broken", "has space", 9000));
        Assert.True(f.IsFavorite(list[1]));
        Assert.False(f.IsFavorite(list[0]));

        var again = ServerFavorites.Load(f.Save());
        var resolved = again.Resolve(list);
        Assert.Equal(["My box", "Zeta Realm"], resolved.Select(s => s.Name));
        Assert.True(resolved[0].IsCustom);
        Assert.Equal("PvE", resolved[0].Type);
        // Older saved lines without a type still load.
        Assert.Equal("", ServerFavorites.Load(["custom|Old|old.example.org:9000"]).Custom.Single().Type);

        Assert.False(again.Toggle(resolved[0])); // unstarring a custom server removes it
        Assert.Equal(["Zeta Realm"], again.Resolve(list).Select(s => s.Name));
        // A starred server that left the list still shows, by address.
        Assert.Equal("zeta.example.org:9000", again.Resolve([]).Single().Name);
    }
}
