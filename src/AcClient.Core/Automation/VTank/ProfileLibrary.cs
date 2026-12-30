using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AcClient.Core.Automation.VTank;

/// <summary>
/// Where the player's metas, routes and loot profiles are: Documents\Virindi or the folder chosen in Options, with
/// a folder for each kind.
/// MetaFiles, NavProfiles and LootProfiles are RynthAi's; the plugins look for them in their own data folder,
/// so a folder link (junction) is left there. VirindiTank is what LifeTank reads, copied once from a Decal
/// install; LifeTank\Routes and LifeTank\Profiles are what LifeTank saves.
/// <see cref="Prepare"/> brings the files over the first time and never deletes one.
/// </summary>
public static class ProfileLibrary
{
    /// <summary>LifeTank's VirindiTank folder before there was a library.</summary>
    public const string OldVTankFolder = @"C:\Turbine\Plugins-Dev\VirindiTank";

    public static readonly string[] RynthFolders = ["MetaFiles", "NavProfiles", "LootProfiles"];
    private static readonly string[] VTankFiles = [".met", ".af", ".nav", ".utl", ".usd"];

    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Virindi");
    public static string Root { get; set; } = DefaultRoot;
    /// <summary>The library's folders before the player chose another: LifeTank's saved paths into them are turned too.</summary>
    private static string[] _former = [];

    /// <summary>The folder for what the player typed: the usual one when blank or not a full path.</summary>
    public static string RootFor(string? chosen)
    {
        chosen = chosen?.Trim().Trim('"') ?? "";
        try { return Path.IsPathFullyQualified(chosen) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen)) : DefaultRoot; }
        catch (ArgumentException) { return DefaultRoot; }
    }
    public static string VTankFolder => Path.Combine(Root, "VirindiTank");
    public static string Routes => Path.Combine(Root, "LifeTank", "Routes");
    public static string Profiles => Path.Combine(Root, "LifeTank", "Profiles");

    /// <summary>
    /// Makes the folders and brings the player's files into them. <paramref name="rynth"/> is Virindi's own rynth
    /// folder, <paramref name="lifeTank"/> its lifetank folder. Returns what was done or failed, for the log.
    /// </summary>
    public static List<string> Prepare(string rynth, string lifeTank, string oldVTank = OldVTankFolder)
    {
        var said = new List<string>();
        string? before = null;
        // Two clients started together: one moves, the other waits for it.
        using var one = new Mutex(false, "Virindi.ProfileLibrary");
        try { one.WaitOne(TimeSpan.FromMinutes(1)); } catch (AbandonedMutexException) { }
        try
        {
            string rootsFile = Path.Combine(rynth, "profile-roots.txt");
            Try("Folder", () => { before = Remember(rootsFile, Path.Combine(rynth, "suite", "RynthAi", RynthFolders[0])); return null; });
            foreach (string name in RynthFolders)
                Try(name, () => Share(Path.Combine(rynth, "suite", "RynthAi", name), Path.Combine(Root, name), Path.Combine(rynth, "before-documents", name)));
            Try("VirindiTank", () => CopyOnce(From("VirindiTank", oldVTank), VTankFolder, VTankFiles));
            Try("Routes", () => CopyOnce(From(@"LifeTank\Routes", Path.Combine(lifeTank, "routes")), Routes, [".json"]));
            Try("Profiles", () => CopyOnce(From(@"LifeTank\Profiles", Path.Combine(lifeTank, "profiles")), Profiles, [".json"]));
        }
        finally { one.ReleaseMutex(); }
        return said;

        // After a change of folder the files come from the last one, not from where they were first.
        string From(string name, string first) =>
            before is not null && Directory.Exists(Path.Combine(before, name)) ? Path.Combine(before, name) : first;

        void Try(string what, Func<string?> step)
        {
            try { if (step() is { } done) said.Add($"{what}: {done}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                said.Add($"{what}: left where it was. {e.Message}");
            }
        }
    }

    /// <summary>Notes the folder used last when it isn't <see cref="Root"/>, and reads the ones used before. Returns the last one.</summary>
    private static string? Remember(string file, string link)
    {
        var roots = File.Exists(file) ? File.ReadAllLines(file).Where(l => l.Length > 0).ToList() : [];
        string? last = new DirectoryInfo(link).LinkTarget is { } target ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(target)) : null;
        if (last is not null && Same(last, Root)) last = null;
        if (last is not null && !roots.Exists(r => Same(r, last)))
        {
            roots.Add(last);
            File.WriteAllLines(file, roots);
        }
        _former = roots.Where(r => !Same(r, Root)).ToArray();
        return last;
    }

    private static bool Same(string a, string b) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copies <paramref name="old"/>'s files to <paramref name="shared"/> (a file already there stays), keeps the old folder
    /// as <paramref name="kept"/> and links the old place to the new. The full paths saved in settings go on working.
    /// </summary>
    private static string? Share(string old, string shared, string kept)
    {
        if (new DirectoryInfo(old).LinkTarget is { } target)
        {
            if (Same(target, shared))
            {
                Directory.CreateDirectory(shared);
                return null;
            }
            int moved = Directory.Exists(target) ? Copy(target, shared, null) : 0;
            Directory.CreateDirectory(shared);
            Directory.Delete(old); // the link only
            try { Link(old, shared); }
            catch
            {
                Link(old, target);
                throw;
            }
            return $"{moved} files copied to {shared}; {target} is unchanged";
        }
        int copied = Directory.Exists(old) ? Copy(old, shared, null) : 0;
        Directory.CreateDirectory(shared);
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        bool had = Directory.Exists(old);
        if (had)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            for (int n = 2; Directory.Exists(kept); n++) kept = $"{kept.Split(" (")[0]} ({n})";
            Directory.Move(old, kept);
        }
        try { Link(old, shared); }
        catch
        {
            if (had && !Directory.Exists(old)) Directory.Move(kept, old);
            throw;
        }
        return had ? $"{copied} files copied to {shared}; the old folder is kept as {kept}" : null;
    }

    /// <summary>Copies a folder's files the first time, whole or not at all.</summary>
    private static string? CopyOnce(string from, string to, string[] extensions)
    {
        if (Directory.Exists(to)) return null;
        if (!Directory.Exists(from))
        {
            Directory.CreateDirectory(to);
            return null;
        }
        string part = to + ".part";
        int copied = Copy(from, part, extensions);
        Directory.CreateDirectory(part);
        Directory.Move(part, to);
        return $"{copied} files copied to {to}; {from} is unchanged";
    }

    private static int Copy(string from, string to, string[]? extensions)
    {
        int copied = 0;
        foreach (string file in Directory.EnumerateFiles(from, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (extensions is not null && !extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            string dest = Path.Combine(to, Path.GetRelativePath(from, file));
            if (File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
            copied++;
        }
        return copied;
    }

    public static bool IsLink(string folder) => new DirectoryInfo(folder).LinkTarget is not null;

    /// <summary>A junction: unlike a symbolic link it needs no administrator. .NET can't make one, so Windows' mklink does.</summary>
    private static void Link(string at, string to)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{at}\" \"{to}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        using var made = Process.Start(start) ?? throw new IOException("mklink didn't start");
        string error = made.StandardError.ReadToEnd();
        made.WaitForExit();
        if (made.ExitCode != 0 || !IsLink(at)) throw new IOException("Couldn't link the folder. " + error.Trim());
    }


    /// <summary>A saved LifeTank profile's paths into the old VirindiTank folder, turned to the library's copy once there is one.</summary>
    public static string? Repoint(string? json)
    {
        if (json is null || !Directory.Exists(VTankFolder)) return json;
        foreach (string old in _former.Select(r => Path.Combine(r, "VirindiTank")).Prepend(OldVTankFolder))
            json = Regex.Replace(json, Regex.Escape(old.Replace(@"\", @"\\")) + @"(?=""|\\)", _ => VTankFolder.Replace(@"\", @"\\"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return json;
    }
}
