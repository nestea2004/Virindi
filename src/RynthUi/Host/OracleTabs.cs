using ImGuiNET;

namespace RynthCore.Engine.ImGuiBackend.Panels;

/// <summary>
/// RynthOracle's Skills, Attributes and Progress tabs. In RynthCore they hold its Skills panel, which reads
/// and raises the character through acclient.exe; Virindi has its own character window for those, so the
/// tabs say so and open it at the page.
/// </summary>
internal static class OracleTabs
{
    /// <summary>0 skills, 1 attributes, 2 progress; -1 none ("/rc oracle-skills &lt;tab|off&gt;").</summary>
    public static int Active = -1;

    public static bool IsOracle(string panelKey) => panelKey.Contains("RynthOracle/Oracle", StringComparison.Ordinal);

    public static void Draw()
    {
        string what = Active switch { 0 => "skills", 1 => "attributes and vitals", _ => "level and experience" };
        ImGui.Spacing();
        ImGui.TextWrapped($"Your {what} are in Virindi's own character window, where you can raise them too.");
        ImGui.Spacing();
        if (ImGui.Button("Open the character window")) RynthCore.Engine.RynthUi.OpenCharacter?.Invoke(Active);
    }
}
