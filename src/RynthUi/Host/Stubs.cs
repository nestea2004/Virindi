// What RynthCore's panels ask of the original client, answered by Virindi or left out.
// Engine/ holds RynthCore's own files; everything they expect around them is here.
global using RynthCore.Engine.Host;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;

namespace RynthCore.Engine.Host
{
    internal static class HostPaths
    {
        /// <summary>The folder the panels keep their files in (Virindi's own user folder).</summary>
        public static string Root = Path.Combine(Path.GetTempPath(), "virindi-rynth");
    }
}

namespace RynthCore.Engine
{
    internal static class RynthLog
    {
        public static void UI(string text) => EntryPoint.Note(text);
        public static void Compat(string text) => EntryPoint.Note(text);
        public static void Info(string text) => EntryPoint.Note(text);
        public static void Warn(string text) => EntryPoint.Note(text);
        public static void Plugin(string text) => EntryPoint.Note(text);
    }

    internal static class EntryPoint
    {
        public static string BuildStamp = "in Virindi";
        public static IntPtr ImGuiNativeHandle;
        private static readonly object Sync = new();
        private static readonly Queue<string> Recent = new();
        private static long _seq;

        public static void NoteManualReload() { }
        public static long RecentLogSeq { get { lock (Sync) return _seq; } }
        public static string[] GetRecentLogLines(out long lastSeq) { lock (Sync) { lastSeq = _seq; return Recent.ToArray(); } }
        public static void Note(string text)
        {
            lock (Sync)
            {
                Recent.Enqueue($"{DateTime.Now:HH:mm:ss} {text}");
                _seq++;
                while (Recent.Count > 500) Recent.Dequeue();
            }
        }
    }

    internal static class EngineLifecycle
    {
        public static void SignalReload() => RynthUi.Reload = true;
    }

    internal static class EngineThreads
    {
        public static Thread Start(string name, Action run)
        {
            var t = new Thread(() => run()) { IsBackground = true, Name = name };
            t.Start();
            return t;
        }
    }
}

namespace RynthCore.Engine.Plugins
{
    internal static class EngineSettings
    {
        public static bool EnableImGuiBackend => RynthUi.Running;
        public static bool EnableImGuiShell => false;
        public static bool RememberWindowLayout => true;
        public static bool PopOutReturnsToLastSpot => true;
    }

    internal static class EngineSettingsFile
    {
        public static void WriteAtomic(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".new";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
    }

    /// <summary>A plugin as the owner of windows.</summary>
    internal sealed class LoadedPlugin(string name)
    {
        public string DisplayName = name;
        public bool Failed;
        public string VersionString => DisplayName.Split(' ', 2) is [_, var v] ? v : "";
    }

    internal static unsafe class PluginManager
    {
        public const int EmbedDrawn = 1, EmbedNotReady = 0, EmbedNoPlugin = -1, EmbedFailed = -2;

        /// <summary>A plugin's remote command (RynthPluginApplyRemoteCommand), as RynthCore sends one. False: no such plugin or export.</summary>
        public static bool SendPluginCommand(string plugin, string action, string value)
        {
            var apply = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(RynthUi.Export?.Invoke(plugin, "RynthPluginApplyRemoteCommand") ?? IntPtr.Zero);
            if (apply == null || string.IsNullOrEmpty(action)) return false;
            IntPtr a = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(action);
            IntPtr v = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(value ?? "");
            try { apply(a, v); return true; }
            catch { return false; }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(a); System.Runtime.InteropServices.Marshal.FreeHGlobal(v); }
        }

        /// <summary>Has a plugin draw one of its windows' insides in the ImGui window begun now.</summary>
        public static int RenderEmbed(string plugin, ReadOnlySpan<byte> surface, Vector2 size, out Vector2 want)
        {
            want = Vector2.Zero;
            if (RynthUi.Character.Length == 0) return EmbedNotReady;
            var draw = (delegate* unmanaged[Cdecl]<byte*, float, float, float*, float*, int>)(RynthUi.Export?.Invoke(plugin, "RynthPluginRenderEmbed") ?? IntPtr.Zero);
            if (draw == null) return EmbedNoPlugin;
            float w = 0, h = 0;
            int result;
            fixed (byte* s = surface) result = draw(s, size.X, size.Y, &w, &h);
            want = new Vector2(float.IsFinite(w) ? MathF.Max(0, w) : 0, float.IsFinite(h) ? MathF.Max(0, h) : 0);
            return result is EmbedDrawn or EmbedFailed ? result : EmbedNotReady;
        }

        public static IEnumerable<LoadedPlugin> Plugins => (RynthUi.Plugins?.Invoke() ?? []).Select(p => new LoadedPlugin(p.Name));
        public static string PluginDirectory => RynthUi.PluginFolder;
        public static event Action? PluginsUnloaded;
        public static void Unloaded() => PluginsUnloaded?.Invoke();
    }
}

namespace RynthCore.Engine.Compatibility
{
    internal static class LoginLifecycleHooks { public static bool HasObservedLoginComplete => RynthUi.Character.Length > 0; }

    internal static class MemoryUse { public static void Mark(string what) { } }

    internal static class SessionStateRegistry
    {
        public static string LastCharacterName => RynthUi.Character;
    }

    internal static class ChatHooks
    {
        /// <summary>"Hide retail chat": here, Virindi's own chat window.</summary>
        public static volatile bool SuppressOriginalChat;
        public static volatile bool ChatPanelShown;
        /// <summary>Enter types in RynthChat: its panel is open and Virindi's chat window is hidden.</summary>
        public static bool RynthChatOwnsChat => SuppressOriginalChat && ChatPanelShown;
    }

    internal static class RynthCoreChatCommands
    {
        private sealed class Nothing : IDisposable { public void Dispose() { } }
        private static readonly Nothing None = new();
        public static IDisposable PlayerLine() => None;
    }

    /// <summary>The player's place and turn, as Virindi last had them.</summary>
    internal static class PlayerPhysicsHooks
    {
        public static bool TryGetPlayerPoseSnapshot(out uint cell, out float x, out float y, out float z, out float qw, out float qx, out float qy, out float qz)
        {
            (cell, x, y, z, qw, qx, qy, qz) = (0, 0, 0, 0, 1, 0, 0, 0);
            if (RynthUi.PlayerPose?.Invoke() is not { } p) return false;
            (cell, x, y, z) = (p.Cell, p.Local.X, p.Local.Y, p.Local.Z);
            (qw, qx, qy, qz) = (p.Rotation.W, p.Rotation.X, p.Rotation.Y, p.Rotation.Z);
            return true;
        }

        /// <summary>Your compass heading (0 = north, clockwise).</summary>
        public static bool TryGetPlayerCompassSnapshot(out float heading)
        {
            heading = 0;
            if (!TryGetPlayerPoseSnapshot(out _, out _, out _, out _, out float qw, out _, out _, out float qz)) return false;
            heading = HeadingMath.CompassFromYaw(qw, qz);
            return true;
        }
    }

    internal static class SelectedTargetHooks
    {
        public static bool IsInstalled => RynthUi.Selected != null;
        public static uint ReadCurrentSelectedId() => RynthUi.Selected?.Invoke().Id ?? 0;
    }
    internal static class ClientHelperHooks
    {
        public static uint GetPlayerId() => RynthUi.PlayerId?.Invoke() ?? 0;
        public static uint GetSelectedItemId() => RynthUi.Selected?.Invoke().Id ?? 0;
    }
    internal static class ClientObjectHooks
    {
        public static bool TryGetItemType(uint id, out uint flags) { flags = RynthUi.Selected?.Invoke().ItemType ?? 0; return flags != 0; }
        public static bool TryGetSnapshotName(uint id, out string name) => TryGetObjectName(id, out name);
        public static bool TryGetSnapshotItemType(uint id, out uint flags) => TryGetItemType(id, out flags);
        public static bool TryGetObjectWcid(uint id, out uint wcid) { wcid = RynthUi.Selected?.Invoke().Wcid ?? 0; return wcid != 0; }
        public static bool TryGetSnapshotPwdInfo(uint id, out uint flags, out uint a, out uint b) { a = b = 0; flags = RynthUi.Selected?.Invoke().Flags ?? 0; return RynthUi.Selected != null; }
        public static bool TryGetObjectInstanceIdProperty(uint id, uint property, out uint value) { value = RynthUi.Selected?.Invoke().PetOwner ?? 0; return value != 0; }
        public static bool TryGetSnapshotAttackable(uint id, out bool attackable) { attackable = RynthUi.Selected?.Invoke().Attackable == true; return RynthUi.Selected != null; }
        public static bool TryGetObjectName(uint id, out string name) { name = RynthUi.Selected?.Invoke().Name ?? ""; return name.Length > 0; }
        public static IEnumerable<uint> LiveObjectIds => RynthUi.ObjectIds?.Invoke() ?? [];
        public static bool TryGetSnapshotPosition(uint id, out uint cell, out float x, out float y, out float z)
        {
            (cell, x, y, z) = (0, 0, 0, 0);
            if (RynthUi.ObjectPlace?.Invoke(id) is not { } at) return false;
            (cell, x, y, z) = (at.Cell, at.Local.X, at.Local.Y, at.Local.Z);
            return true;
        }
    }

    internal static class AcMouseOver { public static int Current() => 0; }
    internal static class AcMouseOverRules { public static bool UnderUiPanelClickThrough(int over, bool down, bool game) => false; }

    internal enum ChatCommandOrigin { Player }
    internal static class AcMainThreadQueue
    {
        public static bool EnqueueChatCommand(string text, ChatCommandOrigin origin) { RynthUi.Command?.Invoke(text); return true; }
        public static void EnqueueWriteToChat(string text, int type) => RynthUi.Write?.Invoke(text);
        public static void EnqueueOverlaySelect(uint id) => RynthUi.SelectObject?.Invoke(id);
    }
}

namespace RynthCore.Engine.UI
{
    internal static class OverlayHost
    {
        /// <summary>The bar's panels, in order.</summary>
        public static readonly List<(string Title, object? Factory)> Panels = new();
        public static IReadOnlyList<(string Title, object? Factory)> GetPanels() => Panels;
    }

    /// <summary>RynthCore's older panels, which Virindi doesn't have: nothing to show, hide or sync.</summary>
    internal static class AvaloniaOverlay
    {
        public static bool IsRunning => false;
        public static float InputScale => RynthCore.Engine.ImGuiBackend.EngineFrameController.FontScale;
        public static bool ChatCtrlGatedClickThrough;
        public static bool RadarCtrlGatedClickThrough;
        public static void ActivateBarButton(string title) { }
        public static void SetDockedBarSuppressed(bool on) { }
        public static void SyncDockedBarPosition(double left, double top) { }
        public static void CloseAvaloniaCopy(string title) { }
        public static void PostToUi(Action action) { }
        public static void TogglePanelOnUiThread(string title) { }
        public static bool IsPanelOpen(string title) => false;
    }

    internal static class RynthAiDashboardState
    {
        private static string File_ => Path.Combine(HostPaths.Root, "bar_collapsed.txt");
        private static bool? _collapsed;
        // Which drawers are out: RynthAi's own window keeps that itself.
        public static bool RangesOpen => false;
        public static bool PatrolOpen => false;
        public static void SetRangesOpen(bool open) { }
        public static void SetPatrolOpen(bool open) { }
        public static bool QuickOpen => false;
        public static void SetQuickOpen(bool open) { }
        public static bool DrawerMoved(string key) => false;
        public static void SetDrawerMoved(string key, bool moved) { }
        public static bool BarCollapsed => _collapsed ??= File.Exists(File_);
        public static void SetBarCollapsed(bool on)
        {
            _collapsed = on;
            UiBackgroundWriter.Enqueue("bar collapsed", () =>
            {
                Directory.CreateDirectory(HostPaths.Root);
                if (on) File.WriteAllText(File_, "1"); else File.Delete(File_);
            });
        }
    }
}

namespace RynthCore.Engine.ImGuiBackend
{
    /// <summary>The pictures in plugins' windows: Virindi's own item and spell icons.</summary>
    internal static class ScriptIcons
    {
        public static bool TryGet(UI.ScriptWindows.ScriptIconKind kind, uint id, out IntPtr texture)
        {
            texture = id == 0 ? IntPtr.Zero : RynthUi.Icon?.Invoke((UiIcon)kind, id) ?? IntPtr.Zero;
            return texture != IntPtr.Zero;
        }
    }
}

namespace RynthCore.Engine.UI.Sections
{
    /// <summary>A server a plugin window is only for. Virindi tells them none, so those windows stay away.</summary>
    internal sealed record ServerState(string Id, bool Active);
}

namespace RynthCore.Engine.UI.Data
{
    internal static class PluginExportBinder
    {
        /// <summary>An export of the running plugin whose name contains this, or zero.</summary>
        public static IntPtr Resolve(string plugin, string export) => RynthUi.Export?.Invoke(plugin, export) ?? IntPtr.Zero;
    }

    internal static class UiSources
    {
        public static readonly PluginStatusSource PluginStatus = new();
        public static readonly LogSource Log = new();
        public static readonly TrackerSource Tracker = new();
        public static readonly ChatSource Chat = new();
        public static readonly SettingsSource Settings = new();
        public static readonly RynthAiSource RynthAi = new();
        public static readonly NavSource Nav = new();
        public static readonly PatrolSource Patrol = new();
        public static readonly DamageSource Damage = new();
        public static readonly MonsterRulesSource MonsterRules = new();
        public static readonly ItemsSource Items = new();
        public static readonly MonsterDetailSource MonsterDetail = new();
        public static readonly RadarSource Radar = new();
        public static readonly LuaSource Lua = new();
        public static readonly RynthNavSource RynthNav = new();
        public static readonly RynthNavAtlasSource RynthNavAtlas = new();
        public static readonly MobLocationSource MobLocations = new();
        public static readonly RynthNavArrowWatch RynthNavArrowWatch = new();
        public static readonly ProgressionSource Progression = new();

        static UiSources()
        {
            UiDataHub.Register(Chat);
            UiDataHub.Register(PluginStatus);
            UiDataHub.Register(Log);
            UiDataHub.Register(Tracker);
            foreach (UiSource s in new UiSource[] { Settings, RynthAi, Nav, Patrol, Damage, MonsterRules, MonsterDetail, Items, Radar, Lua, RynthNav, RynthNavAtlas, MobLocations, RynthNavArrowWatch, Progression }) UiDataHub.Register(s);
        }
    }

    internal readonly record struct PluginStatusRow(string Label, string State, bool IsError);

    internal sealed class PluginStatusSource : UiSource<PluginStatusRow[]>
    {
        public PluginStatusSource() : base("PluginStatus", periodMs: 1000) { }
        protected internal override void Poll()
        {
            var rows = (RynthUi.Plugins?.Invoke() ?? []).Select(p => new PluginStatusRow(p.Name, p.State, p.Failed)).ToArray();
            if (Current?.Value is not { } was || !was.AsSpan().SequenceEqual(rows)) Publish(rows);
        }
        protected internal override void Reset() => ClearSnapshot();
    }
}

namespace RynthCore.Engine.UI.Data.Discord
{
    /// <summary>RynthCore can pass chat on to Discord. Not here: nothing said in game leaves Virindi.</summary>
    internal static class ChatDiscord
    {
        public static void PumpTick() { }
        public static void PumpRead<T>(T added) { }
        public static void PumpSourceReset() { }
    }
}

namespace RynthCore.Engine.ImGuiBackend
{
    internal static class EngineFrameController { public static float FontScale = 1f; }

    /// <summary>Panels in windows of their own, outside the game's. Not in Virindi yet.</summary>
    internal static class ImGuiPopOuts
    {
        public static bool InPopOutFrame => false;
        public static int FrameNumber => ImGuiNET.ImGui.GetFrameCount();
        public static Vector2 PanelOrigin => Vector2.Zero;
        public static bool IsPopped(string title) => false;
        public static void Close(string title) { }
        public static void BeginMoveCurrent() { }
        public static void ReportContentSize(Vector2 size) { }
        public static Vector2 ClientOriginOnScreen() => Vector2.Zero;
        public static void ReplaceFontAtlas(IntPtr old, IntPtr fresh) { }
        public static void NoteChatKey() { }
    }

    internal static class UnderUiLayer { public static void AddWindowList(ImGuiNET.ImDrawListPtr list) { } }

    internal static class UiCost
    {
        public const int PanelHost = 0;
        public static long Mark => 0;
        public static long Start() => 0;
        public static void StopPanel(string title, long at) { }
        public static void StopPopped(string title, long at) { }
        public static void StopExclusive(int what, long at, long mark, int count) { }
    }

    /// <summary>The keys going to RynthChat's line. Virindi's input calls these in place of the window hook.</summary>
    internal static class Win32Backend
    {
        public static volatile bool ChatCaptureActive, AvaloniaTextInputActive, ImGuiTextInputActive;
        public static bool HeldButtonsBelongToGame => false;
        public static Action? OnChatCaptureActivated, OnChatTellSelected, OnChatSend, OnChatCancel, OnChatUp, OnChatDown,
            OnChatPaste, OnChatCopy, OnChatCut, OnChatSelectAll;
        public static Action<char>? OnChatChar;
        public static Action<bool>? OnChatBackspace, OnChatDelete, OnChatHome, OnChatEnd;
        public static Action<bool, bool>? OnChatLeft, OnChatRight;
        public static Func<bool>? OnChatSelectionCopy;
        public static void RequestTellSelected() => OnChatTellSelected?.Invoke();
        public static void ReturnFocusToGame() => ChatCaptureActive = false;
    }
}

namespace RynthCore.Engine.Compatibility
{
    internal static class IltInfo { public static bool IsIlt => false; public static bool PluginLoaded => false; }
}

// Panels Virindi doesn't have yet: the bar leaves out the ones with no face registered.
namespace RynthCore.Engine.ImGuiBackend.Panels
{
    internal sealed partial class RynthAiFace { public const string Title = "RynthAi"; }
    internal static class InventoryFace { public const string Title = "Inventory"; }
    internal static class SenseFace { public const string Title = "Sense"; }
    internal static class MiniRemoteFace { public const string Title = "Mini Remote"; }
    internal static class ItemToolFace { public const string Title = "Item Tool"; }
    internal static class BountiesFace { public const string Title = "Bounties"; }
    internal static class GuardianFace { public const string Title = "Guardian"; }
}

namespace RynthCore.Engine.ImGuiBackend.Hud
{
    internal readonly record struct HealthObservation(float Ratio);

    /// <summary>Monster health, as Virindi last heard it.</summary>
    internal static class MonsterHudData
    {
        public static bool TryGetHealth(uint id, out HealthObservation health)
        {
            float? ratio = RynthUi.HealthOf?.Invoke(id);
            health = new HealthObservation(ratio ?? 0);
            return ratio is not null;
        }
    }

    /// <summary>The recall spells' names, from the game's spell table.</summary>
    internal static class PortalSpellTable
    {
        public static void EnsureLoadQueued() { }
        public static bool TryGetName(uint id, out string name) { name = RynthUi.SpellName?.Invoke(id) ?? ""; return name.Length > 0; }
        public static bool Ready => RynthUi.SpellName != null;
        /// <summary>The spell's icon id: Virindi doesn't give it here, so the panel draws its own mark.</summary>
        public static bool TryGetIcon(uint id, out uint iconId) { iconId = 0; return false; }
    }

    /// <summary>Portal space and the seconds after landing. Virindi sends a raise at once, so nothing is held.</summary>
    internal static class PlayerLifecycleLog { public static bool InWorldTransition => false; }
    internal static class WorldTransitionState
    {
        public static long HoldDeadline(long deadline, long now, bool inTransition, long waitMs) => inTransition ? now + waitMs : deadline;
    }

}

namespace RynthCore.Engine.ImGuiBackend.Panels
{
    /// <summary>RynthCore's World Map and Mini Map windows aren't in Virindi (it has its own); RynthNav's buttons for them stay hidden.</summary>
    internal static class WorldMapFace { public const string Title = "World Map"; }
    internal static class MiniMapFace { public const string Title = "Mini Map"; }
}

namespace RynthCore.Engine.UI
{
    /// <summary>A command as the player would type it (the Skills icon's "/ro ..." to Oracle's tabs).</summary>
    internal static class ServerMenus { public static void Run(string command) => RynthUi.Command?.Invoke(command); }
}
