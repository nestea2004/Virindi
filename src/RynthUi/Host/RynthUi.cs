using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.ImGuiBackend.Panels;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using Gui = ImGuiNET.ImGui;

namespace RynthCore.Engine;

/// <summary>The selected object, with its item type as the game's flags.</summary>
public readonly record struct UiSelection(uint Id, string Name, uint ItemType, uint Wcid = 0, uint Flags = 0, uint PetOwner = 0, bool Attackable = false);
public readonly record struct UiPlugin(string Name, string State, bool Failed);
/// <summary>A picture of the ground (a texture of the host's) and the world rectangle it covers, in AC units (192 a landblock).</summary>
public readonly record struct UiMapPicture(IntPtr Texture, float West, float South, float Width, float Height);

/// <summary>What an icon in a plugin's window is asked for by.</summary>
public enum UiIcon { Icon, Object, Spell }

/// <summary>Keys the chat line being typed understands.</summary>
public enum UiChatKey { Enter, Escape, Backspace, Delete, Left, Right, Home, End, Up, Down, Paste, Copy, Cut, SelectAll }

/// <summary>Draws one batch: triangles with their corners, colours (RGBA bytes) and texture spots, inside a clip box.</summary>
public unsafe delegate void UiBatch(Vector4 clip, ImDrawVert* corners, int cornerCount, ushort* indices, int indexCount, IntPtr texture);

/// <summary>
/// RynthCore's bar and panels, run by Virindi instead of RynthCore's engine. One per process (the panels'
/// state is static); game thread only. The panels keep their files under the folder given to Start.
/// </summary>
public static unsafe class RynthUi
{
    public static Func<string, string, IntPtr>? Export { get; set; }
    public static Func<UiSelection>? Selected { get; set; }
    public static Func<uint>? PlayerId { get; set; }
    public static Func<uint, string?>? SpellName { get; set; }
    public static Func<IEnumerable<UiPlugin>>? Plugins { get; set; }
    /// <summary>The texture for an icon in a plugin's window (zero: none, or not yet). 1 is the font's.</summary>
    public static Func<UiIcon, uint, IntPtr>? Icon { get; set; }
    public static Action<string>? Command { get; set; }
    public static Action<string>? Write { get; set; }
    /// <summary>
    /// The host's own world map, which RynthCore's "World Map" panel name opens (the RynthAi dashboard's
    /// World button): whether it is showing, and a toggle. Null: no world map, and the button is hidden.
    /// </summary>
    public static Func<bool>? WorldMapShown { get; set; }
    /// <summary>Selects an object in the game, as clicking it would (the Radar's dots).</summary>
    public static Action<uint>? SelectObject { get; set; }
    /// <summary>The objects the client knows, and where one stands (cell, and x, y, z in the cell's landblock).</summary>
    public static Func<IEnumerable<uint>>? ObjectIds { get; set; }
    public static Func<uint, (uint Cell, Vector3 Local)?>? ObjectPlace { get; set; }
    /// <summary>A creature's last known health, 0 to 1 (null: not known).</summary>
    public static Func<uint, float?>? HealthOf { get; set; }
    /// <summary>
    /// The host's picture of the ground round a world point (x, y from the world's south-west corner), sharp
    /// enough for <c>reach</c> units round it if it can be: the Radar's backdrop outdoors. Null: none yet.
    /// </summary>
    public static Func<float, float, float, UiMapPicture?>? MapPicture { get; set; }
    /// <summary>The player's cell, place in its landblock and rotation (null: not in the world).</summary>
    public static Func<(uint Cell, Vector3 Local, Quaternion Rotation)?>? PlayerPose { get; set; }
    public static Action? ToggleWorldMap { get; set; }
    public static string Character { get; set; } = "";
    /// <summary>The server a running plugin is for (null: none is).</summary>
    public static Func<(string Id, string Name)?>? Server { get; set; }
    public static string PluginFolder { get; set; } = "";
    /// <summary>The bar's reload button was pressed.</summary>
    public static bool Reload { get; set; }

    private static IntPtr _context;
    private static float _scale = 1f;
    private static int _theme;
    private static bool _ready, _started;
    private static long _nextManifests;

    /// <summary>The panels were started, so plugins can have windows.</summary>
    public static bool Running => _started;

    /// <summary>The ImGui context everything here draws in; plugins are given it as they load, before the panels start.</summary>
    public static IntPtr Context()
    {
        if (_context == IntPtr.Zero) _context = Gui.CreateContext();
        return _context;
    }

    /// <summary>The font picture changed: hand <see cref="FontPicture"/> to the renderer.</summary>
    public static bool FontsChanged { get; set; }

    public static void Start(string folder, float scale)
    {
        if (_started) return;
        _started = true;
        HostPaths.Root = folder;
        _scale = EngineFrameController.FontScale = scale;
        Gui.SetCurrentContext(Context());
        var io = Gui.GetIO();
        io.NativePtr->IniFilename = null; // the panels keep their own places
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        NativeLibrary.TryLoad("cimgui", typeof(Gui).Assembly, null, out EntryPoint.ImGuiNativeHandle);
        RynthTheme.Apply(Gui.GetStyle(), scale);
        RynthTheme.EnsureLoaded();

        ChatFace.Register();
        ChatFiltersFace.Register();
        ChatWindowFace.RegisterAll();
        P1Faces.Register(trackerPresent: true);
        SettingsFace.Register();
        DamageFace.Register();
        DamageDetailFace.Register();
        ItemsFace.Register();
        DungeonMapFace.Register();
        RadarFace.Register();
        LuaFace.Register();
        RynthNavFace.Register();
        RynthNavArrowFace.Register();
        SkillsFace.Register();
        Buttons();
        ChatModel.EnsureSettingsLoaded();
        ChatModel.InstallInput();
        if (!ImGuiFonts.StartInitialBake(scale)) { ImGuiFonts.Build(io, scale); _ready = FontsChanged = true; }
    }

    /// <summary>The bar's buttons: a panel that only shows a plugin's data has one while that plugin runs.</summary>
    public static void Buttons()
    {
        bool Has(string plugin) => Plugins?.Invoke().Any(p => !p.Failed && p.Name.Contains(plugin, StringComparison.OrdinalIgnoreCase)) == true;
        OverlayHost.Panels.Clear();
        if (Has("RynthChat")) OverlayHost.Panels.Add((ChatFace.Title, null));
        if (Has("RynthTracker")) OverlayHost.Panels.Add(("Tracker", null));
        if (Has("RynthAi")) OverlayHost.Panels.Add((RadarFace.Title, null)); // drawn from RynthAi's radar
        if (Has("RynthLua")) OverlayHost.Panels.Add((LuaFace.Title, null));
        if (Has("RynthNav")) OverlayHost.Panels.Add((RynthNavFace.Title, null));
        OverlayHost.Panels.Add(("Status", null));
        OverlayHost.Panels.Add(("Log", null));
        UI.Sections.PluginWindows.Changed();
        _nextManifests = 0;
    }

    /// <summary>The interface scale changed: the text is drawn again at its new size, not stretched.</summary>
    public static void Rescale(float scale)
    {
        if (!_started || scale == _scale) return;
        Gui.SetCurrentContext(_context);
        _scale = EngineFrameController.FontScale = scale;
        RynthTheme.Apply(Gui.GetStyle(), scale);
        ImGuiFonts.RequestRebuild();
        ImGuiPanelHost.OnLayoutSwitched(); // everything takes its saved place again, at the new size
        ImGuiBar.OnLayoutSwitched();
    }

    /// <summary>Passes plugin data to the panels and their orders back. After the plugins' own turn.</summary>
    public static void Step()
    {
        UiDataHub.Step();
        Compatibility.PlayerProgressHooks.Prefetch();
        ImGuiBackend.Panels.OracleSkillsEmbed.Sweep(Environment.TickCount64);
        if (!_started || Character.Length == 0 || Environment.TickCount64 < _nextManifests) return;
        _nextManifests = Environment.TickCount64 + 2000; // as often as RynthCore reads them
        var manifests = new List<UI.Sections.SectionManifest>();
        var server = Server?.Invoke();
        foreach (var p in Plugins?.Invoke() ?? [])
        {
            if (p.Failed) continue;
            string name = p.Name.Split(' ')[0];
            var get = (delegate* unmanaged[Cdecl]<IntPtr>)(Export?.Invoke(name, "RynthPluginGetSectionsJson") ?? IntPtr.Zero);
            if (get == null) continue;
            var manifest = UI.Sections.SectionManifestParser.Parse(name, Marshal.PtrToStringUTF8(get()), out _);
            manifests.Add(server is { } on ? ServerViewsFace.WithWindow(manifest, on.Id, on.Name) : manifest);
        }
        UI.Sections.PluginWindows.Sync(manifests, server is { } here ? [new UI.Sections.ServerState(here.Id, true)] : []);
    }

    /// <summary>The plugins were unloaded: everything bound to them is let go of before anything else runs.</summary>
    public static void PluginsGone()
    {
        Export = null;
        Compatibility.PlayerProgressHooks.Reset();
        OracleSkillsEmbed.Clear();
        if (_started) UI.Sections.PluginWindows.Sync([], []);
        UI.ScriptWindows.ScriptWindowRegistry.Reset();
        Owners.Clear();
        PluginManager.Unloaded();
        UiDataHub.Step();
        Win32Backend.ChatCaptureActive = false;
    }

    /// <summary>Builds a frame. False: nothing to draw yet (the fonts are still being made).</summary>
    public static bool Frame(Vector2 size, float seconds)
    {
        if (!_started || size.X <= 1 || size.Y <= 1) return false;
        Gui.SetCurrentContext(_context);
        var io = Gui.GetIO();
        if (!_ready)
        {
            if (!ImGuiFonts.SwapFinished(io, _scale, out string made)) return false;
            RynthLog.UI("fonts " + made);
            _ready = FontsChanged = true;
        }
        else if (ImGuiFonts.PumpRebuild(io, _scale, out string again)) { RynthLog.UI("fonts " + again); FontsChanged = true; }
        io.DisplaySize = size;
        io.DeltaTime = seconds > 0 ? seconds : 1f / 60;
        RynthTheme.RefreshStyle(ref _theme);
        if (FontsChanged) Gui.GetIO().Fonts.GetTexDataAsRGBA32(out IntPtr _, out int _, out int _);
        Gui.NewFrame();
        try
        {
            ImGuiPanelHost.RestoreOnce();
            if (Character.Length > 0)
                foreach (var p in Plugins?.Invoke() ?? [])
                {
                    var draw = p.Failed ? null : (delegate* unmanaged[Cdecl]<void>)(Export?.Invoke(p.Name.Split(' ')[0], "RynthPluginRender") ?? IntPtr.Zero);
                    if (draw != null) draw(); // the small windows a plugin puts up itself
                }
            if (ImGuiBar.Visible) ImGuiBar.Draw(_scale);
            ImGuiPanelHost.DrawAll(_scale);
            SettingsDrawerBodies.EndFrame();
        }
        catch (Exception e) { RynthLog.UI("a panel failed: " + e); Failed?.Invoke(e); }
        Win32Backend.ImGuiTextInputActive = io.WantTextInput;
        Gui.Render();
        return true;
    }

    public static Action<Exception>? Failed { get; set; }

    /// <summary>The font picture, RGBA, four bytes a pixel.</summary>
    public static (byte[] Pixels, int Width, int Height) FontPicture()
    {
        Gui.GetIO().Fonts.GetTexDataAsRGBA32(out IntPtr p, out int w, out int h);
        var pixels = new byte[w * h * 4];
        Marshal.Copy(p, pixels, 0, pixels.Length);
        Gui.GetIO().Fonts.SetTexID(1);
        FontsChanged = false;
        return (pixels, w, h);
    }

    public static void Draw(UiBatch batch)
    {
        ImDrawData* data = Gui.GetDrawData().NativePtr;
        if (data == null) return;
        for (int n = 0; n < data->CmdListsCount; n++)
        {
            var list = ((ImDrawList**)data->CmdLists.Data)[n];
            var corners = (ImDrawVert*)list->VtxBuffer.Data;
            var indices = (ushort*)list->IdxBuffer.Data;
            var cmds = (ImDrawCmd*)list->CmdBuffer.Data;
            for (int i = 0; i < list->CmdBuffer.Size; i++)
            {
                var c = cmds[i];
                if (c.UserCallback != IntPtr.Zero || c.ElemCount == 0) continue;
                if (c.ClipRect.Z <= c.ClipRect.X || c.ClipRect.W <= c.ClipRect.Y) continue;
                int first = (int)c.VtxOffset;
                batch(c.ClipRect, corners + first, list->VtxBuffer.Size - first, indices + c.IdxOffset, (int)c.ElemCount, c.TextureId);
            }
        }
    }

    // ------------------------------------------------------------------ mouse and keys

    /// <summary>The mouse is over the bar or a panel, or dragging one: the game doesn't get it.</summary>
    public static bool WantsMouse => _ready && Gui.GetIO().WantCaptureMouse;
    /// <summary>A panel's text box is being typed in.</summary>
    public static bool WantsText => _ready && Gui.GetIO().WantTextInput;
    /// <summary>The chat line of RynthChat's panel is being typed.</summary>
    public static bool ChatTyping => Win32Backend.ChatCaptureActive;
    public static bool Typing => WantsText || ChatTyping;
    /// <summary>RynthChat's panel stands in for Virindi's chat window (its "Hide Virindi's chat" option).</summary>
    public static bool ReplacesChat => ChatHooks.RynthChatOwnsChat;

    public static void MouseAt(float x, float y) { if (_started) Gui.GetIO().AddMousePosEvent(x, y); }
    public static void MouseAway() => MouseAt(-float.MaxValue, -float.MaxValue);
    public static void MouseButton(int button, bool down) { if (_started) Gui.GetIO().AddMouseButtonEvent(button, down); }
    public static void Wheel(float x, float y) { if (_started) Gui.GetIO().AddMouseWheelEvent(x, y); }
    public static void Key(ImGuiKey key, bool down) { if (_started) Gui.GetIO().AddKeyEvent(key, down); }
    public static void Character_(uint c) { if (_started) Gui.GetIO().AddInputCharacter(c); }
    /// <summary>A click outside the panels: a text box in one lets go of the keyboard.</summary>
    public static void Unfocus() { if (_ready) Gui.SetWindowFocus(null); }

    /// <summary>Starts RynthChat's chat line, as Enter does.</summary>
    public static void BeginChat()
    {
        Win32Backend.ChatCaptureActive = true;
        Win32Backend.OnChatCaptureActivated?.Invoke();
    }

    public static void EndChat() { if (ChatTyping) ChatKey(UiChatKey.Escape, false, false); }
    public static void ChatCharacter(char c) => Win32Backend.OnChatChar?.Invoke(c);

    public static void ChatKey(UiChatKey key, bool shift, bool ctrl)
    {
        switch (key)
        {
            case UiChatKey.Enter: Win32Backend.ChatCaptureActive = false; Win32Backend.OnChatSend?.Invoke(); break;
            case UiChatKey.Escape: Win32Backend.ChatCaptureActive = false; Win32Backend.OnChatCancel?.Invoke(); break;
            case UiChatKey.Backspace: Win32Backend.OnChatBackspace?.Invoke(ctrl); break;
            case UiChatKey.Delete: Win32Backend.OnChatDelete?.Invoke(ctrl); break;
            case UiChatKey.Left: Win32Backend.OnChatLeft?.Invoke(shift, ctrl); break;
            case UiChatKey.Right: Win32Backend.OnChatRight?.Invoke(shift, ctrl); break;
            case UiChatKey.Home: Win32Backend.OnChatHome?.Invoke(shift); break;
            case UiChatKey.End: Win32Backend.OnChatEnd?.Invoke(shift); break;
            case UiChatKey.Up: Win32Backend.OnChatUp?.Invoke(); break;
            case UiChatKey.Down: Win32Backend.OnChatDown?.Invoke(); break;
            case UiChatKey.Paste: Win32Backend.OnChatPaste?.Invoke(); break;
            case UiChatKey.Copy: if (Win32Backend.OnChatSelectionCopy?.Invoke() != true) Win32Backend.OnChatCopy?.Invoke(); break;
            case UiChatKey.Cut: Win32Backend.OnChatCut?.Invoke(); break;
            case UiChatKey.SelectAll: Win32Backend.OnChatSelectAll?.Invoke(); break;
        }
    }

    // ------------------------------------------------------------------ windows plugins draw themselves

    private static readonly Dictionary<string, LoadedPlugin> Owners = new();
    private static LoadedPlugin Owner(string plugin) => Owners.TryGetValue(plugin, out var o) ? o : Owners[plugin] = new LoadedPlugin(plugin);

    /// <summary>A plugin's whole set of windows, as RynthCore's display list. The answer is RynthCore's: 0, or what was wrong.</summary>
    public static int Submit(string plugin, byte* data, int length) => Running ? UI.ScriptWindows.ScriptWindowRegistry.Submit(Owner(plugin), data, length) : -1;
    /// <summary>What the player did in them since the plugin last asked.</summary>
    public static int Events(string plugin, byte* buffer, int capacity, int* remaining)
    {
        if (remaining != null) *remaining = 0;
        return Running ? UI.ScriptWindows.ScriptWindowRegistry.PollEvents(Owner(plugin), buffer, capacity, remaining) : 0;
    }
    /// <summary>Sizes and limits for drawing them (RynthCore's UiInfoNative).</summary>
    public static int Info(void* info) => UI.ScriptWindows.ScriptWindowRegistry.GetInfo((UiInfoNative*)info);

    // What plugins drawing their own windows ask for (RynthCore's UiKit).
    public static uint Colour(int token) => UiKit.GetUiColor(token);
    public static IntPtr Font(int token) => _ready ? UiKit.GetUiFont(token) : IntPtr.Zero;
    public static int PanelOpen(byte* key, int mode) => _started ? UiKit.SetPanelOpen(key, mode) : -1;
    public static int PanelTextSize(byte* key, int delta) => _started ? UiKit.PanelTextSize(key, delta) : -1;
    public static int PanelScale(byte* key, int percent) => _started ? UiKit.PanelScale(key, percent) : -1;
    public static int PanelPopOut(byte* key, int mode) => _started ? UiKit.SetPanelPopOut(key, mode) : -1;
    /// <summary>The inside of one of RynthAi's drawers that shows settings rows.</summary>
    public static float SettingsDrawer(byte* key, float width, float room, int flags) => _started ? UiKit.RenderSettingsDrawer(key, width, room, flags) : -1;
    public static void DragPanel() { if (_started) UiKit.PanelDragWithLastItem(); }

    public static bool IsOpen(string panel) => ImGuiPanelHost.IsOpen(panel);
    /// <summary>Opens a closed panel, closes an open one.</summary>
    public static void Toggle(string panel) => PanelRouter.Toggle(panel);

    /// <summary>
    /// "/rc nav|meta|looteditor|radar|dungeonmap [show|hide|toggle]": RynthAi's Nav, Meta and Loot Editor
    /// windows, which take RynthCore's panels of those names, and RynthCore's Radar and Dungeon Map. The answer for chat, or null when the order wasn't one of them.
    /// </summary>
    /// <summary>Fills the Skills panel's snapshot from the character sheet; false when not in the world. Main thread.</summary>
    public static Func<RynthCore.Engine.Compatibility.PlayerProgress, bool>? ReadProgress { get; set; }
    /// <summary>A whole file of the portal dat by id (the Skills panel's skill and XP tables), or null.</summary>
    public static Func<uint, byte[]?>? PortalFile { get; set; }
    /// <summary>Spends XP (kind 1 attribute, 2 vital, 3 skill) or skill credits (4, training) on stat id; true when sent.</summary>
    public static Func<int, uint, uint, bool>? Train { get; set; }

    /// <summary>Opens Virindi's character window at a page: 0 skills, 1 attributes, 2 progress.</summary>
    public static Action<int>? OpenCharacter { get; set; }

    public static string? EditorWindow(string verb, string mode)
    {
        // RynthOracle says which of its Skills / Attributes / Progress tabs is showing: the Skills panel draws in it.
        if (verb.Equals("oracle-skills", StringComparison.OrdinalIgnoreCase))
        {
            int tab = mode.Trim().ToLowerInvariant() switch { "skills" => 0, "attrs" => 1, "progress" => 2, "off" => -1, _ => -2 };
            if (tab == -2) return "Usage: /rc oracle-skills <skills|attrs|progress|off>";
            OracleSkillsEmbed.Announce();
            if (tab < 0) OracleSkillsEmbed.Clear(); else OracleSkillsEmbed.SetActiveTab(tab);
            return "";
        }
        if (verb.Equals("skills", StringComparison.OrdinalIgnoreCase))
        {
            SkillsRouting.Open(0);
            return "";
        }
        string? title = verb.ToLowerInvariant() switch
        {
            "nav" => "Nav",
            "meta" => "Meta",
            "looteditor" or "loot" => "Loot Editor",
            "radar" => RadarFace.Title,
            "dungeonmap" => DungeonMapFace.Title,
            "lua" => LuaFace.Title,
            _ => null,
        };
        if (title is null) return null;
        if (!_started || !ImGuiPanelHost.HasFace(title)) return $"The {title} window comes with a plugin ({(title == LuaFace.Title ? "RynthLua" : "RynthAi")}), and it isn't running.";
        bool open = ImGuiPanelHost.IsOpen(title);
        switch (mode.ToLowerInvariant())
        {
            case "" or "toggle": Toggle(title); break;
            case "show" or "open": if (!open) Toggle(title); break;
            case "hide" or "close": if (open) Toggle(title); break;
            default: return $"Usage: /rc {verb.ToLowerInvariant()} [show|hide|toggle]";
        }
        return "";
    }
    /// <summary>"/rc settings": the Settings window, opened or closed; on a tab by its name, or searching for words. The answer, if there is one.</summary>
    public static string? Settings(string words)
    {
        if (!_started) return "RynthCore's Settings window isn't ready yet.";
        if (words.Length == 0) { Toggle(SettingsFace.Title); return null; }
        string? answer = null;
        if (SettingsSchema.FindTab(words) is { } tab) SettingsFace.RequestTab(tab.Name);
        else
        {
            int found = SettingsSearch.Count(SettingsSearch.Find(words, SettingsSchema.Tabs));
            SettingsFace.RequestSearch(words);
            answer = found == 0 ? $"No setting matches \"{words}\"." : found == 1 ? $"1 setting matches \"{words}\"." : $"{found} settings match \"{words}\".";
        }
        if (!IsOpen(SettingsFace.Title)) Toggle(SettingsFace.Title);
        return answer;
    }

    /// <summary>The panels' recent messages, for the log.</summary>
    public static string[] Messages => EntryPoint.GetRecentLogLines(out _);
}
