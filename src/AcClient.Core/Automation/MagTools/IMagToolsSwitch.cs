namespace AcClient.Core.Automation.MagTools;

/// <summary>
/// A Mag-Tools feature that can be switched on and off as a whole: the Options page lists every
/// module that implements this, grouped by <see cref="SwitchGroup"/>.
/// </summary>
public interface IMagToolsSwitch
{
    /// <summary>Where the switch is listed ("Macros", "Trackers", "Chat", ...).</summary>
    string SwitchGroup { get; }
    /// <summary>The switch's label.</summary>
    string SwitchLabel { get; }
    /// <summary>A line about what it does.</summary>
    string SwitchHelp { get; }
    bool SwitchOn { get; set; }
}
