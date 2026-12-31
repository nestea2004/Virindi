namespace Virindi;

/// <summary>
/// Which build this is, shown on the login screen: Pre-release 0.1, Pre-release 0.2 (saved
/// accounts and dual logging), Pre-release 0.3 (the 3D map), Pre-release 0.4 (one bag, saved
/// spell bars, LifeTank profiles), Pre-release 0.5 (LifeTank runs VTank metas, accounts and servers
/// side by side), Pre-release 0.5.1 (smoother login, network fixes), Pre-release 0.5.2 (server plugins, faster loading), Pre-release 0.5.3 (fellowship and DreamWeave window fixes), Pre-release 0.5.4 (unseen rooms not drawn, armor with an inside), Pre-release 0.5.5 (Tethana's spells, Fellowship filter, bug reports), Pre-release 0.5.6 (character options, first person, the original client's missing keys), and on. Keep project.godot's config/version and the export
/// preset's file and product versions in step.
/// </summary>
public static class VersionInfo
{
    public const string Number = "0.5.6";
    public const string Name = "Pre-release " + Number;
}
