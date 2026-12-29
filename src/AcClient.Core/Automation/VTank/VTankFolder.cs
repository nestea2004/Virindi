namespace AcClient.Core.Automation.VTank;

/// <summary>
/// The files in VirindiTank's folder and its subfolders (metas, routes, loot profiles): listed, and
/// found by the name a player or a meta gives. Only read.
/// </summary>
public static class VTankFolder
{
    /// <summary>A file: its <paramref name="Name"/> without extension, the subfolder it is in ("" at the top) and its full path.</summary>
    public sealed record Entry(string Name, string Folder, string Path)
    {
        /// <summary>The name with its subfolder, as "/vt meta load" takes it.</summary>
        public string RelativeName => Folder.Length == 0 ? Name : Folder + "\\" + Name;

        /// <summary>For lists: the name first, so a narrow list cuts off the folder and not the name.</summary>
        public string Label => Folder.Length == 0 ? Name : $"{Name}   ({Folder})";
    }

    private static readonly EnumerationOptions Deep = new()
    {
        RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = 0,
    };

    /// <summary>Every file with <paramref name="extension"/> (".met"): the folder's own first, then the subfolders', by name. Empty when the folder isn't there.</summary>
    public static List<Entry> List(string folder, string extension)
    {
        folder = folder.Trim();
        if (folder.Length == 0 || !Directory.Exists(folder)) return [];
        try
        {
            return Directory.EnumerateFiles(folder, "*" + extension, Deep)
                .Select(path => new Entry(Path.GetFileNameWithoutExtension(path),
                    (Path.GetDirectoryName(Path.GetRelativePath(folder, path)) ?? "").Replace('/', '\\'), path))
                .OrderBy(e => e.Folder.Length > 0).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Folder, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    /// <summary>
    /// The file meant by <paramref name="name"/> (with or without extension or subfolder): the one at that
    /// place, else one of that name under <paramref name="near"/> (the running meta's folder), else the
    /// first of that name in any subfolder. Null when there is none.
    /// </summary>
    public static Entry? Find(string folder, string name, string extension, string near = "")
    {
        name = name.Trim().Trim('"').Replace('/', '\\');
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
        if (name.Length == 0) return null;
        var all = List(folder, extension);
        bool Same(string a) => a.Equals(name, StringComparison.OrdinalIgnoreCase);
        string under = near.Length == 0 ? "" : near.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return all.FirstOrDefault(e => Same(e.RelativeName))
            ?? (under.Length > 0 ? all.FirstOrDefault(e => Same(e.Name) && e.Path.StartsWith(under, StringComparison.OrdinalIgnoreCase)) : null)
            ?? all.FirstOrDefault(e => Same(e.Name));
    }
}
