namespace Virindi;

/// <summary>
/// Which build this is, shown on the login screen: Pre-release 0.1, then Pre-release 0.2 (saved
/// accounts and dual logging), and on. Keep project.godot's config/version and the export
/// preset's file and product versions in step.
/// </summary>
public static class VersionInfo
{
    public const string Number = "0.2";
    public const string Name = "Pre-release " + Number;
}
