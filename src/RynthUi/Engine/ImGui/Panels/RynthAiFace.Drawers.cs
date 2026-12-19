// ============================================================================
//  RynthCore.Engine - ImGui/Panels/RynthAiFace.Drawers.cs
//  The RynthAi dashboard's left-edge drawers that draw with the dashboard's
//  own helpers (DashboardDrawers.cs has the tabs and the slide; the Ranges
//  drawer is RangesSlideOut.cs):
//    Loaded files  meta state and bot activity, then the Profile / Nav / Loot
//                  / Meta pickers and the Loot Editor button. Until
//                  2026-10-05 this block folded out inside the dashboard
//                  (the caret on the control row); a popped-out dashboard
//                  still shows it inline that way (no drawers popped out).
//    Patrol        this dungeon's hazard cells (mark / unmark / clear), the
//                  recorded hazards and the saved routes. Was the Patrol
//                  launcher's right-click popup; right-click now opens this
//                  drawer (popped out: still the popup).
//    Mini Remote   RynthAi's Mini Remote (session rates, target, summon,
//                  item slots, toggles, bank, rebuff, Translate, Guardian)
//                  with its Options menu. The plugin draws it here through
//                  RynthPluginRenderEmbed("miniremote") and says how big it
//                  wants the panel; its drawer tab opens it (popped out
//                  there are no drawers: the Mini Remote window instead).
//  AC thread only (inside the dashboard's Draw).
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class RynthAiFace
{
    /// <summary>The size factor the static helpers (Px) draw at, for a drawer body drawn outside the face (SettingsDrawerBodies).</summary>
    internal static void UseScale(float k) => _k = k;

    /// <summary>
    /// The Dungeon Patrol settings, hazard cells and saved routes (the Patrol launcher's right-click).
    /// Internal: RynthAi's own dashboard window shows its body too (SettingsDrawerBodies).
    /// </summary>
    internal sealed class PatrolDrawer : RynthAiDrawer
    {
        private bool _sub;
        // Settings > Navigation > Dungeon Patrol, drawn here too (2026-10-14).
        private readonly SettingsRows _rows = new();
        private static SettingRow[]? _settingRows;
        private static SettingRow[] SettingRows => _settingRows ??= QuickSettings.SectionRows("Navigation", "Dungeon Patrol");

        public override string Key => "patrol";
        public override string Icon => PhosphorIcons.Footprints;
        public override string Name => "patrol drawer";
        public override bool SavedOpen => RynthAiDashboardState.PatrolOpen;
        public override void SaveOpen(bool open) => RynthAiDashboardState.SetPatrolOpen(open);

        public override string TabTooltip(bool right) =>
            "Patrol: the Dungeon Patrol settings, this dungeon's hazard cells, recorded hazards and saved routes\n(also: right-click Patrol). Click to slide it out.";

        public override float Width(float k) => 290 * k;

        public override float Height(float k)
        {
            // Never taller than the screen: the body scrolls instead.
            float screen = ImGuiNET.ImGui.GetIO().DisplaySize.Y;
            return screen > 1 ? MathF.Min(500 * k, MathF.Max(200 * k, screen - 8 * k)) : 500 * k;
        }

        public override void Update(bool showing)
        {
            if (showing == _sub) return;
            _sub = showing;
            if (showing)
            {
                UiSources.Patrol.Subscribe(); UiSources.Patrol.RequestRefresh();
                UiSources.Settings.Subscribe(); UiSources.Settings.RequestRefresh();
            }
            else
            {
                UiSources.Patrol.Unsubscribe();
                UiSources.Settings.Unsubscribe();
            }
        }

        public override void DrawPanel(Vector2 origin, float panelW, float panelH, float k)
        {
            float y = PanelFrame(origin, panelW, panelH, k, PhosphorIcons.Footprints, "PATROL & ROUTES", null, "Hide the patrol drawer");
            float x = origin.X + Pad * k;
            DrawBody(x, y, panelW - 2 * Pad * k, MathF.Max(1, origin.Y + panelH - Pad * k - y), k);
        }

        /// <summary>
        /// Start patrol, the settings and the lists in a <paramref name="w"/> x <paramref name="h"/> child at
        /// (<paramref name="x"/>, <paramref name="y"/>) that scrolls. Returns what they took (pixels), for a
        /// host that fits its height to them (RynthAi's own dashboard window, SettingsDrawerBodies).
        /// </summary>
        public float DrawBody(float x, float y, float w, float h, float k)
        {
            // A scrolling child for the lists. A child window is clipped to its parent's clip rect,
            // so the host's slide clip covers it too.
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
            Vector2 size = new(w, MathF.Max(1, h));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            bool open = ImGuiNET.ImGui.BeginChild("##patrol_body", size, ImGuiChildFlags.None, ImGuiWindowFlags.NoBackground);
            ImGuiNET.ImGui.PopStyleVar();
            float contentH = 200 * k;
            try
            {
                if (open)
                {
                    if (Mini(PhosphorIcons.Play + " Start patrol"))
                        RynthAiCommands.SendNavCommand("{\"Cmd\":\"dunPatrol\"}");
                    ImGuiNET.ImGui.SetItemTooltip("Start the Dungeon Patrol here (the same as left-clicking Patrol).");

                    // The settings, with the Settings panel's rows (right-click one to pin it to My settings).
                    Section("SETTINGS");
                    _rows.Sync();
                    float rw = ImGuiNET.ImGui.GetContentRegionAvail().X - 2 * k;
                    ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
                    ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 0));
                    SettingRow[] rows = SettingRows;
                    for (int i = 0; i < rows.Length; i++)
                    {
                        if (!rows[i].IsVisible(_rows.Data)) continue;
                        ImGuiNET.ImGui.PushID(i);
                        _rows.DrawRow(rows[i], rw);
                        ImGuiNET.ImGui.PopID();
                    }
                    ImGuiNET.ImGui.PopStyleVar();
                    ImGuiNET.ImGui.PopFont();

                    PatrolInfo info = UiSources.Patrol.Current?.Value ?? new PatrolInfo();
                    PatrolBody(info, withTitle: false);
                    contentH = ImGuiNET.ImGui.GetCursorPosY() + 2 * k;   // content space: the scroll is in it
                }
            }
            finally { ImGuiNET.ImGui.EndChild(); }
            return contentH;
        }
    }

    // From RynthAiFace.cs.
    private static float _k = 1f;
    private static float Px(float v) => v * _k;
    private static uint Amber => RynthTheme.Highlight;
    private static uint BtnFill => RynthTheme.Button;
    private static uint BtnBord => RynthTheme.Border;
    private static uint Lighten(uint abgr) => Scale(abgr, 1.25f, 12);
    private static uint Darken(uint abgr) => Scale(abgr, 0.8f, 0);
    private static uint Scale(uint abgr, float k, int add)
    {
        uint c(int shift) => (uint)Math.Min(255, (int)(((abgr >> shift) & 0xFF) * k) + add) << shift;
        return (abgr & 0xFF000000) | c(16) | c(8) | c(0);
    }

    /// <summary>The patrol lists at the cursor (the popup's body and the Patrol drawer's).</summary>
    private static void PatrolBody(PatrolInfo info, bool withTitle)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Dash10));
        if (withTitle)
        {
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Dash11));
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Accent), PatrolTitle);
            ImGuiNET.ImGui.PopFont();
        }

        Section("THIS DUNGEON");
        if (info.InDungeon)
        {
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), $"0x{info.CurrentLandblock}  ·  {info.CurrentHazards} hazard cell(s)");
            if (info.CurrentHazards > 0)
            {
                ImGuiNET.ImGui.SameLine();
                if (Mini("Clear##cur"))
                    RynthAiCommands.SendNavCommand($"{{\"Cmd\":\"clearHazards\",\"NavName\":\"{info.CurrentLandblock}\"}}", refreshPatrol: true);
            }
            if (Mini(MarkHazardLabel))
                RynthAiCommands.SendNavCommand("{\"Cmd\":\"markHazardHere\"}", refreshPatrol: true);
            ImGuiNET.ImGui.SameLine();
            if (Mini("Unmark"))
                RynthAiCommands.SendNavCommand("{\"Cmd\":\"unmarkHazardHere\"}", refreshPatrol: true);
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Dash9));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, RynthTheme.VecOf(RynthTheme.TextMuted));
            ImGuiNET.ImGui.TextWrapped("Stand on the lava/acid, click Mark, then re-run Patrol.");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.PopFont();
        }
        else
        {
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.TextMuted), "Not in a dungeon.");
        }

        Section($"RECORDED HAZARDS ({info.Dungeons.Length})");
        if (info.Dungeons.Length == 0)
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.TextMuted), "None recorded yet.");
        for (int i = 0; i < info.Dungeons.Length; i++)
        {
            DungeonHazards d = info.Dungeons[i];
            ImGuiNET.ImGui.PushID(i);
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), $"0x{d.Landblock}  ·  {d.Cells} cell(s)");
            ImGuiNET.ImGui.SameLine();
            if (Mini("Clear"))
                RynthAiCommands.SendNavCommand($"{{\"Cmd\":\"clearHazards\",\"NavName\":\"{d.Landblock}\"}}", refreshPatrol: true);
            ImGuiNET.ImGui.PopID();
        }
        if (info.Dungeons.Length > 0 && Mini("Clear all recorded hazards"))
            RynthAiCommands.SendNavCommand("{\"Cmd\":\"clearHazardsAll\"}", refreshPatrol: true);

        Section($"SAVED ROUTES ({info.Routes.Length})");
        if (info.Routes.Length == 0)
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.TextMuted), "No .nav routes saved.");
        foreach (string name in info.Routes)
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), "• " + name);

        ImGuiNET.ImGui.PopFont();
    }

    private const string PatrolTitle = PhosphorIcons.Footprints + " PATROL & ROUTES";
    private const string MarkHazardLabel = PhosphorIcons.Warning + " Mark cell as hazard";

    private static void Section(string text)
    {
        ImGuiNET.ImGui.Dummy(new Vector2(0, Px(4)));
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Dash9));
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.TextMuted), text);
        ImGuiNET.ImGui.PopFont();
    }

    private static bool Mini(string label)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Dash9));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, BtnFill);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Lighten(BtnFill));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, Darken(BtnFill));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Amber);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, BtnBord);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Px(2f));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Px(6), Px(1)));
        bool clicked = ImGuiNET.ImGui.Button(label);
        ImGuiNET.ImGui.PopStyleVar(3);
        ImGuiNET.ImGui.PopStyleColor(5);
        ImGuiNET.ImGui.PopFont();
        return clicked;
    }
}
