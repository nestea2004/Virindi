using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui.LifeTank;

/// <summary>The saved routes: one JSON file each in Documents\Virindi\LifeTank\Routes\&lt;name&gt;.json (LifeTank's Routes folder).</summary>
public static class NavRouteFiles
{
    public static string Folder => ProfileLibrary.Routes;

    public static string PathFor(string name) => $"{Folder}/{NavRoute.FileName(name)}.json";

    /// <summary>The saved routes' names, sorted.</summary>
    public static List<string> List()
    {
        var names = new List<string>();
        using var dir = DirAccess.Open(Folder);
        if (dir is null) return names;
        foreach (var file in dir.GetFiles())
            if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) names.Add(file[..^5]);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    public static bool Exists(string name) => FileAccess.FileExists(PathFor(name));

    public static NavRoute? Load(string name)
    {
        string path = PathFor(name);
        if (!FileAccess.FileExists(path)) return null;
        var route = NavRoute.FromJson(FileAccess.GetFileAsString(path));
        if (route is not null && string.IsNullOrWhiteSpace(route.Name)) route.Name = name;
        return route;
    }

    /// <summary>A VirindiTank route file found in its folder: read, or why it couldn't be.</summary>
    public sealed record VTankRouteFile(string Name, string Label, VTankNav? Nav, string? Error);

    /// <summary>
    /// The .nav files in VirindiTank's folder and its subfolders, each read (only read: the folder is the player's
    /// own plugin folder and is never written to), the folder's own first. Null when the folder isn't there.
    /// </summary>
    public static List<VTankRouteFile>? ScanVTank(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder)) return null;
        var found = new List<VTankRouteFile>();
        foreach (var file in VTankFolder.List(folder, ".nav"))
        {
            try { found.Add(new VTankRouteFile(file.Name, file.Label, VTankNav.Parse(System.IO.File.ReadAllBytes(file.Path)), null)); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or FormatException or OverflowException)
            {
                found.Add(new VTankRouteFile(file.Name, file.Label, null, e.Message));
            }
        }
        return found;
    }

    public static bool Save(NavRoute route)
    {
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        using var file = FileAccess.Open(PathFor(route.Name), FileAccess.ModeFlags.Write);
        if (file is null) return false;
        file.StoreString(route.ToJson());
        return true;
    }
}
