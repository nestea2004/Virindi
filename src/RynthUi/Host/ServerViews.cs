using ImGuiNET;
using RynthCore.Engine.ImGuiBackend.Panels;
using RynthCore.Engine.UI.Sections;
using Gui = ImGuiNET.ImGui;

namespace RynthCore.Engine.ImGuiBackend.Panels;

/// <summary>
/// A server plugin's pages as tabs of one window. RynthCore shows them in its Mini Remote, which Virindi
/// doesn't have; RynthILT has no window of its own, so without this there would be nothing of it to see.
/// </summary>
internal sealed class ServerViewsFace(string plugin) : IImGuiPanel
{
    public const string Surface = "virindi:server-views";
    private static readonly Dictionary<string, SectionContribution[]> Views = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PluginWindowFace> _faces = new(StringComparer.Ordinal);

    /// <summary>The manifest, with a window for the pages it has for this server when it has no window itself.</summary>
    public static SectionManifest WithWindow(SectionManifest m, string id, string name)
    {
        var views = m.Contributions.Where(c => c.IsSurface && c.Server.Equals(id, StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Order).ToArray();
        if (views.Length == 0 || m.Windows.Any(w => w.Server.Length > 0)) return m;
        Views[m.Plugin] = views;
        return m with { Windows = [.. m.Windows, new SectionWindowDecl(m.Plugin, "views", name, Surface, "", 600, 560, 360, 240, Bar: true, EdgeToEdge: false, id)] };
    }

    public void Draw()
    {
        if (!Views.TryGetValue(plugin, out var views) || !Gui.BeginTabBar("views", ImGuiTabBarFlags.FittingPolicyScroll)) return;
        foreach (var view in views)
        {
            // "ILT fellowship (RynthILT)": the window says whose it is.
            string label = view.Label.Replace($" ({plugin})", "");
            if (!Gui.BeginTabItem(label + "###" + view.Surface)) continue;
            if (Gui.BeginChild("view"))
            {
                if (!view.Enabled && view.Note.Length > 0) Gui.TextWrapped(view.Note);
                else
                {
                    if (!_faces.TryGetValue(view.Surface, out var face)) _faces[view.Surface] = face = new PluginWindowFace(plugin, view.Surface, label);
                    face.Draw();
                }
            }
            Gui.EndChild();
            Gui.EndTabItem();
        }
        Gui.EndTabBar();
    }
}
