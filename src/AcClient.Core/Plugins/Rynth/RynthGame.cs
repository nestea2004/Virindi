using AcClient.Core.Automation;
using AcClient.Core.Messages;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>Windows drawn by plugins. Bytes as RynthCore lays them out; answers as RynthCore's calls give them.</summary>
public unsafe interface IRynthWindows
{
    int Submit(string plugin, byte* data, int length);
    int Events(string plugin, byte* buffer, int capacity, int* remaining);
    int Info(void* info);
    // For plugins that draw with ImGui themselves: the theme, its fonts, and their panels.
    uint Colour(int token) => 0;
    IntPtr Font(int token) => IntPtr.Zero;
    IntPtr Picture(int kind, uint id) => IntPtr.Zero;
    /// <summary>A picture from a plugin's own pixels (RGBA), until it is freed; zero: it can't be made.</summary>
    IntPtr MakePicture(ReadOnlySpan<byte> rgba, int width, int height) => IntPtr.Zero;
    void FreePicture(IntPtr picture) { }
    int Open(byte* panel, int mode) => -1;
    int PopOut(byte* panel, int mode) => -1;
    int TextSize(byte* panel, int delta) => -1;
    float Drawer(byte* key, float width, float room, int flags) => -1;
    int Scale(byte* panel, int percent) => -1;
    /// <summary>A window's area takes things dragged out of the pack; answers what was let go on it since the last call (0: nothing).</summary>
    uint Dropped(string window, float left, float top, float right, float bottom, bool accepting, out bool dragging) { dragging = false; return 0; }
    void Drag() { }
}

/// <summary>The 3D view as plugins mark it. Positions are as <c>GetObjectPosition</c> gives them, in the player's landblock: east, north, up.</summary>
public interface IRynthView
{
    bool Project(System.Numerics.Vector3 at, out System.Numerics.Vector2 screen);
    System.Numerics.Vector2 Size { get; }
    void Clear();
    /// <summary>
    /// Once a tick, before the plugins' turns: what they marked last tick goes. RynthCore clears its
    /// Nav3D buffer each tick itself, so plugins (RynthVision's radar ring) mark again every tick and
    /// never clear; without this their marks piled up.
    /// </summary>
    void BeginFrame() => Clear();
    /// <summary>Once a tick, after the plugins' turns: what they marked is what's drawn.</summary>
    void CommitFrame() { }
    void Ring(System.Numerics.Vector3 at, float radius, float thickness, float height, uint argb);
    void Line(System.Numerics.Vector3 from, System.Numerics.Vector3 to, float thickness, uint argb);
    void Triangle(System.Numerics.Vector3 a, System.Numerics.Vector3 b, System.Numerics.Vector3 c, uint argb);
    /// <summary>The least ambient light to draw, 0x00RRGGBB (0: none): RynthVision's Dungeon Light.</summary>
    uint LightFloor { get => 0; set { } }
    /// <summary>The ambient light the world asks for and the one drawn, 0xAARRGGBB (0 before the first frame).</summary>
    (uint Client, uint Applied) Ambient => (0, 0);
}

/// <summary>What the plugins can see and do here: the game through <see cref="IBotHost"/>, and the screen's own parts.</summary>
public sealed class RynthGame(IBotHost host)
{
    public IBotHost Host { get; } = host;
    /// <summary>Shows a line in the chat window (text, chat type).</summary>
    public Action<string, ChatMessageType>? Write { get; init; }
    /// <summary>Runs a line as if the player typed it.</summary>
    public Action<string>? Command { get; init; }
    public Action<string>? Log { get; init; }
    /// <summary>Runs something on the game thread: plugins may call from threads of their own.</summary>
    public Action<Action> Post { get; init; } = a => a();
    public Func<string>? Account { get; init; }
    /// <summary>LifeTank is running: plugins may not move, fight or cast until it stops.</summary>
    public Func<bool>? LifeTank { get; init; }
    internal bool Held => LifeTank?.Invoke() == true;
    /// <summary>What an object is doing (a door: open or shut), when known.</summary>
    public Func<uint, World.MotionState?>? Motion { get; init; }
    /// <summary>An object's height and radius in metres, scale included, when its model has them.</summary>
    public Func<World.WorldObject, (float Height, float Radius)?>? Body { get; init; }
    /// <summary>The character's two option words, once the server sent them.</summary>
    public Func<(uint One, uint Two)?>? Options { get; init; }
    /// <summary>The player's own numbers and what the enchantments and the game's tables make of them.</summary>
    public Func<(World.Character.CharacterStats Stats, World.Character.CharacterRules? Rules, World.CharacterSheet Sheet, World.Combat.EnchantmentRegistry Spells)?>? Character { get; init; }
    /// <summary>The game's 18 shortcut slots.</summary>
    public Func<World.Combat.Shortcuts>? Shortcuts { get; init; }
    /// <summary>Uses a shortcut slot (0), puts something in it (1) or empties it (2).</summary>
    public Action<int, int, uint>? Shortcut { get; set; }
    /// <summary>The keys of an action of the original client's keymap ("UseQuickSlot_1"), as the player reads them.</summary>
    public Func<string, string>? Keys { get; init; }
    /// <summary>One of the original client's panels (7 inventory, 13 spellbook): asks (0), toggles (1), opens (2) or shuts it (3). 1 open, 0 shut, -1 there is none.</summary>
    public Func<int, int, int>? Panel { get; set; }
    /// <summary>What the player last picked: how many picks so far, the object, and how (1 selected, 2 middle-clicked).</summary>
    public (int Count, uint Id, uint How) LastPick { get; private set; }
    public void Picked(uint id, uint how) => LastPick = (LastPick.Count + 1, id, how);
    internal uint SelectedByPlugin;
    private uint _selected;
    /// <summary>Once a frame: a selection no plugin made was the player's.</summary>
    public void WatchSelection()
    {
        uint now = Host.MagSelected ?? 0;
        if (now == _selected) return;
        _selected = now;
        if (now != 0 && now != SelectedByPlugin) Picked(now, 1);
        SelectedByPlugin = 0;
    }
    /// <summary>The address connected to, for the plugins that are for one server.</summary>
    public Func<string>? ServerHost { get; init; }
    /// <summary>Which server this is, as RynthCore words it for plugins.</summary>
    internal Func<string>? ServerState { get; set; }
    internal RynthActs? Acts { get; set; }

    /// <summary>A creature's last known health, 0 to 1, as plugins are told it (null: not known).</summary>
    public float? HealthRatio(uint id) => Acts?.Health(id)?.Ratio;
    /// <summary>A running plugin by (part of) its name.</summary>
    internal Func<string, RynthPlugin?>? Find { get; set; }
    /// <summary>The 3D view, for markers on the ground and labels; null: none.</summary>
    public IRynthView? View { get; set; }
    /// <summary>The ImGui context plugins draw their own windows in; zero: they can't.</summary>
    public IntPtr ImGui { get; init; }
    /// <summary>Where plugins draw windows of their own; null: they can't here.</summary>
    public IRynthWindows? Windows { get; set; }
}
