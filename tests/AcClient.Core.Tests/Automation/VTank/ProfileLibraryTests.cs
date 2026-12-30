using AcClient.Core.Automation.VTank;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public sealed class ProfileLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "virindi library " + Guid.NewGuid().ToString("N"));
    private readonly string _root = ProfileLibrary.Root;
    private string Rynth => Path.Combine(_dir, "rynth");
    private string Old(string name) => Path.Combine(Rynth, "suite", "RynthAi", name);

    public ProfileLibraryTests() => ProfileLibrary.Root = Path.Combine(_dir, "Documents", "Virindi");

    public void Dispose()
    {
        ProfileLibrary.Root = _root;
        foreach (string name in ProfileLibrary.RynthFolders)
            if (ProfileLibrary.IsLink(Old(name))) Directory.Delete(Old(name)); // the link only
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private List<string> Prepare() => ProfileLibrary.Prepare(Rynth, Path.Combine(_dir, "lifetank"), Path.Combine(_dir, "vtank"));

    [Fact]
    public void Files_come_over_once_and_the_old_paths_still_work()
    {
        Put(Path.Combine(Old("MetaFiles"), "sub", "Hunt.af"), "hunt");
        Put(Path.Combine(Old("NavProfiles"), "Town.nav"), "town");
        Put(Path.Combine(ProfileLibrary.Root, "NavProfiles", "Town.nav"), "mine");
        Put(Path.Combine(_dir, "vtank", "a", "Keep.utl"), "keep");
        Put(Path.Combine(_dir, "vtank", "VirindiTank.dll"), "no");
        Put(Path.Combine(_dir, "lifetank", "routes", "Loop.json"), "{}");

        Assert.Equal(4, Prepare().Count);

        Assert.Equal("hunt", File.ReadAllText(Path.Combine(ProfileLibrary.Root, "MetaFiles", "sub", "Hunt.af")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(ProfileLibrary.Root, "NavProfiles", "Town.nav"))); // never replaced
        Assert.Equal("town", File.ReadAllText(Path.Combine(Rynth, "before-documents", "NavProfiles", "Town.nav")));
        Assert.All(ProfileLibrary.RynthFolders, name => Assert.True(ProfileLibrary.IsLink(Old(name))));
        // A plugin saving to the path it knows writes to Documents.
        File.WriteAllText(Path.Combine(Old("LootProfiles"), "New.utl"), "new");
        Assert.Equal("new", File.ReadAllText(Path.Combine(ProfileLibrary.Root, "LootProfiles", "New.utl")));
        Assert.True(File.Exists(Path.Combine(ProfileLibrary.VTankFolder, "a", "Keep.utl")));
        Assert.False(File.Exists(Path.Combine(ProfileLibrary.VTankFolder, "VirindiTank.dll")));
        Assert.True(File.Exists(Path.Combine(_dir, "vtank", "a", "Keep.utl")));
        Assert.True(File.Exists(Path.Combine(ProfileLibrary.Routes, "Loop.json")));

        // The next start does nothing, also when the player deleted a file.
        File.Delete(Path.Combine(ProfileLibrary.VTankFolder, "a", "Keep.utl"));
        Assert.Empty(Prepare());
        Assert.False(File.Exists(Path.Combine(ProfileLibrary.VTankFolder, "a", "Keep.utl")));
    }

    [Fact]
    public void A_new_player_gets_empty_folders()
    {
        Assert.Empty(Prepare());
        Assert.All(ProfileLibrary.RynthFolders, name => Assert.True(Directory.Exists(Path.Combine(ProfileLibrary.Root, name)) && ProfileLibrary.IsLink(Old(name))));
        Assert.True(Directory.Exists(ProfileLibrary.VTankFolder) && Directory.Exists(ProfileLibrary.Profiles));
    }

    [Fact]
    public void A_folder_that_cannot_move_stays_in_use()
    {
        Put(Path.Combine(Old("MetaFiles"), "Hunt.af"), "hunt");
        Put(Path.Combine(ProfileLibrary.Root, "MetaFiles"), "a file in the way");
        Assert.Contains(Prepare(), s => s.StartsWith("MetaFiles: left where it was"));
        Assert.Equal("hunt", File.ReadAllText(Path.Combine(Old("MetaFiles"), "Hunt.af")));
    }

    [Fact]
    public void Another_folder_takes_the_files_along()
    {
        Put(Path.Combine(Old("MetaFiles"), "Hunt.af"), "hunt");
        Put(Path.Combine(_dir, "vtank", "Keep.utl"), "keep");
        Prepare();
        string first = ProfileLibrary.Root, tank = ProfileLibrary.VTankFolder;
        File.WriteAllText(Path.Combine(first, "MetaFiles", "Hunt.af"), "edited");
        Put(Path.Combine(tank, "Later.met"), "later");
        ProfileLibrary.Root = Path.Combine(_dir, "Local", "Virindi");
        string json = System.Text.Json.JsonSerializer.Serialize(new { Folder = tank });

        Prepare();
        Assert.Equal("edited", File.ReadAllText(Path.Combine(ProfileLibrary.Root, "MetaFiles", "Hunt.af")));
        Assert.Equal("later", File.ReadAllText(Path.Combine(ProfileLibrary.VTankFolder, "Later.met")));
        Assert.True(File.Exists(Path.Combine(first, "MetaFiles", "Hunt.af")));
        File.WriteAllText(Path.Combine(Old("MetaFiles"), "New.af"), "new");
        Assert.True(File.Exists(Path.Combine(ProfileLibrary.Root, "MetaFiles", "New.af")));

        Assert.Empty(Prepare()); // and at later starts a character's saved path still follows
        using var doc = System.Text.Json.JsonDocument.Parse(ProfileLibrary.Repoint(json)!);
        Assert.Equal(ProfileLibrary.VTankFolder, doc.RootElement.GetProperty("Folder").GetString());
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("somewhere", false)]
    [InlineData(" \"C:/My Files/Virindi/\" ", true)]
    public void The_folder_typed_in_options(string typed, bool taken) =>
        Assert.Equal(taken ? @"C:\My Files\Virindi" : ProfileLibrary.DefaultRoot, ProfileLibrary.RootFor(typed));

    [Fact]
    public void Saved_paths_follow_the_copy()
    {
        const string json = """{"Folder":"C:\\Turbine\\Plugins-Dev\\VirindiTank","MetaFile":"c:\\turbine\\plugins-dev\\virinditank\\x\\Hunt.met","Other":"C:\\Turbine\\Plugins-Dev\\VirindiTankClassicLooter"}""";
        Assert.Equal(json, ProfileLibrary.Repoint(json)); // no copy yet
        Prepare();
        using var doc = System.Text.Json.JsonDocument.Parse(ProfileLibrary.Repoint(json)!);
        Assert.Equal(ProfileLibrary.VTankFolder, doc.RootElement.GetProperty("Folder").GetString());
        Assert.Equal(Path.Combine(ProfileLibrary.VTankFolder, "x", "Hunt.met"), doc.RootElement.GetProperty("MetaFile").GetString());
        Assert.EndsWith("ClassicLooter", doc.RootElement.GetProperty("Other").GetString());
    }
}
