using AcClient.Core.Automation.VTank;
using Godot;

namespace Virindi.Plugins;

/// <summary>
/// Brings the metas, routes and loot profiles to Documents\Virindi (<see cref="ProfileLibrary"/>) while the player
/// signs in; the plugins and LifeTank wait for it. VIRINDI_PROFILES names another folder. Offline checks and
/// previews leave the player's folders alone unless it is set.
/// </summary>
public static class ProfileFolders
{
    private static Task _move = Task.CompletedTask;

    public static void Start(bool offline)
    {
        string? other = System.Environment.GetEnvironmentVariable("VIRINDI_PROFILES");
        if (!string.IsNullOrWhiteSpace(other)) ProfileLibrary.Root = other;
        else if (offline) return;
        string rynth = ProjectSettings.GlobalizePath("user://rynth"), lifeTank = ProjectSettings.GlobalizePath("user://lifetank");
        _move = Task.Run(() =>
        {
            foreach (string line in ProfileLibrary.Prepare(rynth, lifeTank)) GD.Print("[Profiles] " + line);
        });
    }

    /// <summary>Waits for the first start's copying; at once after that.</summary>
    public static void Ready()
    {
        try { _move.Wait(); }
        catch (AggregateException e) { GD.PushWarning("[Profiles] " + e.InnerException?.Message); }
        _move = Task.CompletedTask;
    }
}
