namespace AcClient.Core.Tests;

/// <summary>
/// Where the tests that read the game's .dat files find them: the folder in the
/// <c>VIRINDI_AC_FOLDER</c> environment variable, else the first of the usual folders that has a
/// client_portal.dat. Those tests pass without checking anything when no dats are found.
/// </summary>
public static class TestDats
{
    public static readonly string Folder = Find();

    public static string File(string name) => Path.Combine(Folder, name);

    private static string Find()
    {
        if (Environment.GetEnvironmentVariable("VIRINDI_AC_FOLDER") is { Length: > 0 } set) return set;
        string[] usual = [@"C:\Turbine\Asheron's Call", @"C:\Games\AC-Dev", @"C:\AC"];
        return usual.FirstOrDefault(f => System.IO.File.Exists(Path.Combine(f, "client_portal.dat"))) ?? usual[0];
    }
}
