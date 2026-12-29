using AcClient.Core.World.Combat;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui.Combat;

/// <summary>The saved spell bars: one file each, user://spellbars/&lt;name&gt;.json, shared by every character and realm.</summary>
public static class SpellBarFiles
{
    public const string Folder = "user://spellbars";

    public static List<SpellBarSet> List()
    {
        var sets = new List<SpellBarSet>();
        using var dir = DirAccess.Open(Folder);
        if (dir is null) return sets;
        foreach (var file in dir.GetFiles())
            if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && SpellBarSet.FromJson(FileAccess.GetFileAsString($"{Folder}/{file}")) is { } set)
                sets.Add(set with { Name = file[..^5] });
        sets.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return sets;
    }

    /// <summary>Writes a set under its name, replacing one already there. False if it couldn't be written.</summary>
    public static bool Save(SpellBarSet set)
    {
        string name = SpellBarSet.FileName(set.Name);
        if (name == "") return false;
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        using var file = FileAccess.Open($"{Folder}/{name}.json", FileAccess.ModeFlags.Write);
        return file is not null && file.StoreString(set.ToJson());
    }

    public static bool Delete(string name) => DirAccess.RemoveAbsolute($"{Folder}/{name}.json") == Error.Ok;
}
