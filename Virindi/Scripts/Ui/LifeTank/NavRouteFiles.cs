using AcClient.Core.Automation.Nav;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui.LifeTank;

/// <summary>The saved routes: one JSON file each in user://lifetank/routes/&lt;name&gt;.json (LifeTank's Routes folder).</summary>
public static class NavRouteFiles
{
    public const string Folder = "user://lifetank/routes";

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

    public static bool Save(NavRoute route)
    {
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        using var file = FileAccess.Open(PathFor(route.Name), FileAccess.ModeFlags.Write);
        if (file is null) return false;
        file.StoreString(route.ToJson());
        return true;
    }
}
