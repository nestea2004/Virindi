using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AcClient.Core.Automation.VTank;

/// <summary>
/// Where the player's metas, routes and loot profiles are: Documents\Virindi, a folder for each kind.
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

    public static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Virindi");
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
        // Two clients started together: one moves, the other waits for it.
        using var one = new Mutex(false, "Virindi.ProfileLibrary");
        try { one.WaitOne(TimeSpan.FromMinutes(1)); } catch (AbandonedMutexException) { }
        try
        {
            foreach (string name in RynthFolders)
                Try(name, () => Share(Path.Combine(rynth, "suite", "RynthAi", name), Path.Combine(Root, name), Path.Combine(rynth, "before-documents", name)));
            Try("VirindiTank", () => CopyOnce(oldVTank, VTankFolder, VTankFiles));
            Try("Routes", () => CopyOnce(Path.Combine(lifeTank, "routes"), Routes, [".json"]));
            Try("Profiles", () => CopyOnce(Path.Combine(lifeTank, "profiles"), Profiles, [".json"]));
        }
        finally { one.ReleaseMutex(); }
        return said;

        void Try(string what, Func<string?> step)
        {
            try { if (step() is { } done) said.Add($"{what}: {done}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                said.Add($"{what}: left where it was. {e.Message}");
            }
        }
    }

    /// <summary>
    /// Copies <paramref name="old"/>'s files to <paramref name="shared"/> (a file already there stays), keeps the old folder
    /// as <paramref name="kept"/> and links the old place to the new. The full paths saved in settings go on working.
    /// </summary>
    private static string? Share(string old, string shared, string kept)
    {
        if (IsLink(old))
        {
            Directory.CreateDirectory(shared);
            return null;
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

    public static bool IsLink(string folder) =>
        Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;

    /// <summary>A junction: unlike a symbolic link it needs no administrator. .NET can't make one, so Windows' mklink does.</summary>
    private static void Link(string at, string to)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{at}\" \"{to}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        using var made = Process.Start(start) ?? throw new IOException("mklink didn't start");
        string error = made.StandardError.ReadToEnd();
        made.WaitForExit();
        if (made.ExitCode != 0 || !IsLink(at)) throw new IOException("Couldn't link the folder. " + error.Trim());
    }

    private static readonly Regex OldPath = new(Regex.Escape(OldVTankFolder.Replace(@"\", @"\\")) + @"(?=""|\\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A saved LifeTank profile's paths into the old VirindiTank folder, turned to the library's copy once there is one.</summary>
    public static string? Repoint(string? json) =>
        json is null || !Directory.Exists(VTankFolder) ? json : OldPath.Replace(json, _ => VTankFolder.Replace(@"\", @"\\"));
}
