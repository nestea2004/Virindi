using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;

namespace AcClient.Core.Tests.Automation.VTank;

public sealed class VTankFolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vtfiles").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Put(string relative, string text = "")
    {
        string path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Lists_the_folders_own_files_first_then_the_subfolders()
    {
        Put("Zed.met"); Put(@"quests\Aerbax\Aerbax.met"); Put("Alpha.MET"); Put(@"quests\Aerbax\notes.txt");
        Assert.Equal(["Alpha", "Zed", @"quests\Aerbax\Aerbax"], VTankFolder.List(_dir, ".met").Select(f => f.RelativeName));
        Assert.Equal(@"Aerbax   (quests\Aerbax)", VTankFolder.List(_dir, ".met")[2].Label);
        Assert.Empty(VTankFolder.List(Path.Combine(_dir, "nowhere"), ".met"));
        Assert.Empty(VTankFolder.List("", ".met"));
    }

    [Fact]
    public void Finds_by_place_then_near_the_meta_then_anywhere()
    {
        string top = Put("Town.nav"), a = Put(@"a\Town.nav"), b = Put(@"b\Town.nav"), aOnly = Put(@"a\Cave.nav"), bCave = Put(@"b\navs\Cave.nav");
        string? Find(string name, string near = "") => VTankFolder.Find(_dir, name, ".nav", near)?.Path;
        Assert.Equal(top, Find("town", Path.Combine(_dir, "b")));
        Assert.Equal(b, Find("b/Town.nav"));
        Assert.Equal(a, Find(@"A\town"));
        Assert.Equal(aOnly, Find("Cave"));
        Assert.Equal(bCave, Find("Cave.nav", Path.Combine(_dir, "b")));
        Assert.Null(Find("Other"));
        Assert.Null(Find(""));
    }

    [Fact]
    public void Commands_find_metas_and_routes_in_subfolders()
    {
        const string Nav = "uTank2 NAV 1.2\r\n1\r\n1\r\n0\r\n42.1\r\n33.6\r\n0\r\n0\r\n";
        Put(@"quests\Hunt\navs\Path.nav", Nav);
        string met = Put(@"quests\Hunt\Hunt.met", "1\r\nCondAct\r\n5\r\nCType\r\nAType\r\nCData\r\nAData\r\nState\r\nn\r\nn\r\nn\r\nn\r\nn\r\n0\r\n");
        var nav = new NavModule();
        var meta = new MetaModule();
        _ = new BotEngine(new FakeBotHost(), [nav, meta]);
        nav.Settings.VTankFolder = meta.Settings.Folder = _dir;

        Assert.True(nav.HasVTankRoute("path"));
        Assert.Equal([@"quests\Hunt\navs\Path"], nav.VTankRouteNames());
        Assert.True(nav.LoadVTankFile("Path", enable: false).Ok);
        Assert.Equal(("Path", 1), (nav.Route.Name, nav.Route.Count)); // saved routes are files: no folder in the name
        Assert.True(nav.LoadVTankFile(@"quests\Hunt\navs\Path", enable: false).Ok);
        Assert.False(nav.LoadVTankFile("Missing", enable: false).Ok);

        meta.LoadFile("hunt");
        Assert.Equal(met, meta.MetaPath);
    }
}
