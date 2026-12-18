namespace Virindi;

/// <summary>
/// Which build this is, shown on the login screen. Pre-release 0.1 came first; every build
/// after it is a pre-release candidate (PRC) numbered from 0.2 on. Keep the export preset's
/// file and product versions in step.
/// </summary>
public static class VersionInfo
{
    public const string Number = "0.1";
    public const string Name = "Pre-release " + Number;
}
