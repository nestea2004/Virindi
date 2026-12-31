using Godot;

namespace Virindi;

public enum WindowModeSetting { Windowed, Borderless, Fullscreen }
public enum VSyncSetting { Off, On, Adaptive }
public enum MsaaSetting { Off, X2, X4, X8 }
public enum ShadowSetting { Off, Low, Medium, High }

/// <summary>
/// How the world is lit. Classic is the retail look as Virindi first drew it. Enhanced adds soft
/// contact shadows (SSAO), glow on bright things, film-style colour, softer sun shadows and light
/// shafts in the haze. Ultra adds light bouncing off the ground and walls (SDFGI and SSIL), which
/// costs the most. Below ground the dungeon lighting stays as tuned.
/// </summary>
public enum LightingSetting { Classic, Enhanced, Ultra }
/// <summary>What the unit frames print on their bars: "812 / 1000", "81%", both, or nothing.</summary>
public enum BarTextSetting { Value, Percent, Both, None }

/// <summary>
/// Video, audio and interface options, kept in the [video], [audio] and [interface] sections of
/// <c>user://settings.cfg</c> beside <see cref="Settings"/>' server/client sections (it never
/// touches those, and never stores a password). <see cref="Current"/> is the live copy;
/// setting a property applies it at once and raises <see cref="Changed"/> with the property name.
/// Call <see cref="Save"/> to write it (the options window does when it closes).
/// </summary>
public sealed class GameSettings
{
    private const string FilePath = "user://settings.cfg";

    /// <summary>The audio bus names. Master is Godot's own; the others send to it.</summary>
    public static class Buses
    {
        public const string Master = "Master";
        public const string Music = "Music";
        public const string Effects = "Effects";
        public const string Ambient = "Ambient";
        public const string Ui = "UI";
        public static readonly string[] All = { Master, Music, Effects, Ambient, Ui };
    }

    private static GameSettings? _current;

    /// <summary>The settings in use, loaded from disk on first use.</summary>
    public static GameSettings Current => _current ??= Load();

    /// <summary>Raised with the changed property's name (e.g. nameof(Fov)); "*" after a reset.</summary>
    public static event Action<string>? Changed;

    /// <summary>Base mouse-look rate in radians per pixel, multiplied by <see cref="MouseSensitivity"/>.</summary>
    public const float MouseLookBase = 0.005f;

    public static readonly Vector2I[] Resolutions =
    {
        new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080), new(2560, 1080),
        new(2560, 1440), new(3440, 1440), new(3840, 2160),
    };

    public static readonly int[] FpsLimits = { 0, 30, 60, 90, 120, 144, 165, 240 };

    // ------------------------------------------------------------------ video

    private WindowModeSetting _windowMode = WindowModeSetting.Windowed;
    private Vector2I _resolution = new(1600, 900);
    private VSyncSetting _vsync = VSyncSetting.On;
    private int _maxFps;
    private bool _showFps = true;
    private float _renderScale = 1f;
    private MsaaSetting _msaa = MsaaSetting.Off;
    private bool _fxaa;
    private ShadowSetting _shadows = ShadowSetting.Medium;
    private LightingSetting _lighting = LightingSetting.Enhanced;
    private int _viewDistance = 2;
    private float _fov = 60f;
    private float _dungeonBrightness = 1f;
    private bool _alwaysDaylight;
    private bool _weather = true;
    private bool _distanceFog = true;

    public WindowModeSetting WindowMode { get => _windowMode; set => Set(ref _windowMode, value, nameof(WindowMode)); }
    /// <summary>The window size when <see cref="WindowMode"/> is Windowed.</summary>
    public Vector2I Resolution { get => _resolution; set => Set(ref _resolution, value, nameof(Resolution)); }
    public VSyncSetting VSync { get => _vsync; set => Set(ref _vsync, value, nameof(VSync)); }
    /// <summary>Frame rate cap; 0 is unlimited.</summary>
    public int MaxFps { get => _maxFps; set => Set(ref _maxFps, Math.Max(0, value), nameof(MaxFps)); }
    /// <summary>The frame rate at the top of the screen while in the world.</summary>
    public bool ShowFps { get => _showFps; set => Set(ref _showFps, value, nameof(ShowFps)); }
    /// <summary>3D resolution relative to the window (0.5-1); the UI stays sharp.</summary>
    public float RenderScale { get => _renderScale; set => Set(ref _renderScale, Mathf.Clamp(value, 0.5f, 1f), nameof(RenderScale)); }
    public MsaaSetting Msaa { get => _msaa; set => Set(ref _msaa, value, nameof(Msaa)); }
    public bool Fxaa { get => _fxaa; set => Set(ref _fxaa, value, nameof(Fxaa)); }
    public ShadowSetting Shadows { get => _shadows; set => Set(ref _shadows, value, nameof(Shadows)); }
    public LightingSetting Lighting { get => _lighting; set => Set(ref _lighting, value, nameof(Lighting)); }
    /// <summary>Landblocks loaded in each direction around the player (1-6; 2 is a 5x5 area).</summary>
    public int ViewDistance { get => _viewDistance; set => Set(ref _viewDistance, Math.Clamp(value, 1, 6), nameof(ViewDistance)); }
    /// <summary>Vertical field of view in degrees.</summary>
    public float Fov { get => _fov; set => Set(ref _fov, Mathf.Clamp(value, 45f, 100f), nameof(Fov)); }

    /// <summary>The light in dungeons away from torches, 0.4 (dark) to 2.5; 1 is the usual.</summary>
    public float DungeonBrightness { get => _dungeonBrightness; set => Set(ref _dungeonBrightness, Mathf.Clamp(value, 0.4f, 2.5f), nameof(DungeonBrightness)); }

    /// <summary>The original client's "Always Daylight Outdoors": it is midday whatever the server's clock says.</summary>
    public bool AlwaysDaylight { get => _alwaysDaylight; set => Set(ref _alwaysDaylight, value, nameof(AlwaysDaylight)); }
    /// <summary>The rain that falls around you (off is the original client's "Disable Most Weather Effects").</summary>
    public bool Weather { get => _weather; set => Set(ref _weather, value, nameof(Weather)); }
    /// <summary>The haze over the distance (off is the original client's "Disable Distance Fog").</summary>
    public bool DistanceFog { get => _distanceFog; set => Set(ref _distanceFog, value, nameof(DistanceFog)); }

    // ------------------------------------------------------------------ audio (linear 0-1)

    private float _masterVolume = 1f, _musicVolume = 0.6f, _effectsVolume = 1f, _ambientVolume = 0.8f, _uiVolume = 0.8f;

    public float MasterVolume { get => _masterVolume; set => Set(ref _masterVolume, Mathf.Clamp(value, 0, 1), nameof(MasterVolume)); }
    public float MusicVolume { get => _musicVolume; set => Set(ref _musicVolume, Mathf.Clamp(value, 0, 1), nameof(MusicVolume)); }
    public float EffectsVolume { get => _effectsVolume; set => Set(ref _effectsVolume, Mathf.Clamp(value, 0, 1), nameof(EffectsVolume)); }
    public float AmbientVolume { get => _ambientVolume; set => Set(ref _ambientVolume, Mathf.Clamp(value, 0, 1), nameof(AmbientVolume)); }
    public float UiVolume { get => _uiVolume; set => Set(ref _uiVolume, Mathf.Clamp(value, 0, 1), nameof(UiVolume)); }

    private bool _muteInBackground = true;
    private bool _inBackground;

    /// <summary>Silences the game while another window has the focus.</summary>
    public bool MuteInBackground { get => _muteInBackground; set => Set(ref _muteInBackground, value, nameof(MuteInBackground)); }

    /// <summary>Another window has the focus (set by Main; not saved).</summary>
    public bool InBackground
    {
        get => _inBackground;
        set { if (_inBackground == value) return; _inBackground = value; ApplyVolumes(); }
    }

    // ------------------------------------------------------------------ interface

    private float _uiScale = 1f;
    private bool _chatTimestamps;
    private int _chatTextSize = DefaultChatTextSize;
    private bool _lockWindows;
    private bool _showQuestStamps;
    private bool _showNames = true;
    private bool _showNpcNames; // off: only the target's name (and players')
    private string _profileFolder = ""; // "": Documents\Virindi. Not reset with the others: the files are there.
    private string _screenshotFolder = ""; // "": the game's own folder (user://screenshots)
    private float _mouseSensitivity = 1f;
    private bool _invertY;
    private bool _invertZoomKeys;
    private float _cameraDistance = 7f;
    private BarTextSetting _barText = BarTextSetting.Value;
    private bool _lowHealthWarning = true;
    private int _buffIconSize = 32;
    private int _debuffIconSize = 32;
    private int _buffsPerRow = 12;
    private int _debuffsPerRow = 12;
    private bool _buffCompactTimers;
    private bool _debuffCompactTimers;
    private bool _buffsCollapsed;
    private bool _debuffsCollapsed;
    private bool _showItemSpells = true;

    /// <summary>The buff bar's icon size range in pixels (the mouse wheel over the bar steps through it).</summary>
    public const int MinBuffIconSize = 16, MaxBuffIconSize = 48;
    /// <summary>How many buff or debuff icons a row may hold before it wraps.</summary>
    public const int MinBuffsPerRow = 6, MaxBuffsPerRow = 20;

    /// <summary>Multiplies the whole 2D UI (0.75-1.5).</summary>
    public float UiScale { get => _uiScale; set => Set(ref _uiScale, Mathf.Clamp(value, 0.75f, 1.5f), nameof(UiScale)); }
    public bool ChatTimestamps { get => _chatTimestamps; set => Set(ref _chatTimestamps, value, nameof(ChatTimestamps)); }
    /// <summary>The chat window's text, in pixels.</summary>
    public int ChatTextSize { get => _chatTextSize; set => Set(ref _chatTextSize, Math.Clamp(value, MinChatTextSize, MaxChatTextSize), nameof(ChatTextSize)); }
    public const int MinChatTextSize = 12, MaxChatTextSize = 28, DefaultChatTextSize = 16;
    /// <summary>Windows and HUD pieces stay where they are: dragging does not move or resize them (the original client's @lockui).</summary>
    public bool LockWindows { get => _lockWindows; set => Set(ref _lockWindows, value, nameof(LockWindows)); }
    /// <summary>Show the quest stamp lines metas and plugins ask the server for (off: only when the player types /myquests).</summary>
    public bool ShowQuestStamps { get => _showQuestStamps; set => Set(ref _showQuestStamps, value, nameof(ShowQuestStamps)); }
    /// <summary>Floating names over players, creatures and NPCs.</summary>
    public bool ShowNames { get => _showNames; set => Set(ref _showNames, value, nameof(ShowNames)); }
    /// <summary>Name plates over NPCs, creatures, portals and lifestones (players' names follow <see cref="ShowNames"/> alone).</summary>
    public bool ShowNpcNames { get => _showNpcNames; set => Set(ref _showNpcNames, value, nameof(ShowNpcNames)); }
    /// <summary>Where screenshots go; empty for the game's own folder.</summary>
    public string ScreenshotFolder { get => _screenshotFolder; set => Set(ref _screenshotFolder, (value ?? "").Trim(), nameof(ScreenshotFolder)); }
    /// <summary>Where the metas, routes and loot profiles are, from the next start; empty for Documents\Virindi.</summary>
    public string ProfileFolder { get => _profileFolder; set => Set(ref _profileFolder, (value ?? "").Trim(), nameof(ProfileFolder)); }
    /// <summary>Mouse-look multiplier (0.1-3); see <see cref="MouseLook"/>.</summary>
    public float MouseSensitivity { get => _mouseSensitivity; set => Set(ref _mouseSensitivity, Mathf.Clamp(value, 0.1f, 3f), nameof(MouseSensitivity)); }
    public bool InvertY { get => _invertY; set => Set(ref _invertY, value, nameof(InvertY)); }
    /// <summary>Numpad + zooms in and - out, instead of + out and - in.</summary>
    public bool InvertZoomKeys { get => _invertZoomKeys; set => Set(ref _invertZoomKeys, value, nameof(InvertZoomKeys)); }
    /// <summary>Default camera distance in metres (3-60); scrolling still zooms from there.</summary>
    public float CameraDistance { get => _cameraDistance; set => Set(ref _cameraDistance, Mathf.Clamp(value, 3f, 60f), nameof(CameraDistance)); }

    /// <summary>What the backpack's Sort button sorts by.</summary>
    public AcClient.Core.World.Inventory.BagSort BagSort { get => _bagSort; set => Set(ref _bagSort, value, nameof(BagSort)); }
    private AcClient.Core.World.Inventory.BagSort _bagSort;

    /// <summary>The spell components drawer at the backpack's side is open.</summary>
    public bool ComponentsOpen { get => _componentsOpen; set => Set(ref _componentsOpen, value, nameof(ComponentsOpen)); }
    private bool _componentsOpen;
    /// <summary>Text on the player and target frames' bars (the target's health is only ever known as a percentage).</summary>
    public BarTextSetting BarText { get => _barText; set => Set(ref _barText, value, nameof(BarText)); }
    /// <summary>The player frame pulses red while health is below a quarter.</summary>
    public bool LowHealthWarning { get => _lowHealthWarning; set => Set(ref _lowHealthWarning, value, nameof(LowHealthWarning)); }
    /// <summary>Buff icon size in pixels (16-48).</summary>
    public int BuffIconSize { get => _buffIconSize; set => Set(ref _buffIconSize, Math.Clamp(value, MinBuffIconSize, MaxBuffIconSize), nameof(BuffIconSize)); }
    /// <summary>Debuff icon size in pixels (16-48).</summary>
    public int DebuffIconSize { get => _debuffIconSize; set => Set(ref _debuffIconSize, Math.Clamp(value, MinBuffIconSize, MaxBuffIconSize), nameof(DebuffIconSize)); }
    /// <summary>Buff icons per row before wrapping (6-20).</summary>
    public int BuffsPerRow { get => _buffsPerRow; set => Set(ref _buffsPerRow, Math.Clamp(value, MinBuffsPerRow, MaxBuffsPerRow), nameof(BuffsPerRow)); }
    /// <summary>Debuff icons per row before wrapping (6-20).</summary>
    public int DebuffsPerRow { get => _debuffsPerRow; set => Set(ref _debuffsPerRow, Math.Clamp(value, MinBuffsPerRow, MaxBuffsPerRow), nameof(DebuffsPerRow)); }
    /// <summary>Small time text on the buff icons themselves instead of a line underneath.</summary>
    public bool BuffCompactTimers { get => _buffCompactTimers; set => Set(ref _buffCompactTimers, value, nameof(BuffCompactTimers)); }
    /// <summary>Small time text on the debuff icons themselves instead of a line underneath.</summary>
    public bool DebuffCompactTimers { get => _debuffCompactTimers; set => Set(ref _debuffCompactTimers, value, nameof(DebuffCompactTimers)); }
    /// <summary>Buffs collapsed to one row, item spells and the overflow folded into a "+N" icon (the bar's arrow tab toggles it).</summary>
    /// <summary>The melee power bar's setting (0-1): a tap of the attack key attacks at it.</summary>
    public float MeleePower { get => _meleePower; set => Set(ref _meleePower, Mathf.Clamp(value, 0f, 1f), nameof(MeleePower)); }
    /// <summary>The missile accuracy bar's setting (0-1).</summary>
    public float MissileAccuracy { get => _missileAccuracy; set => Set(ref _missileAccuracy, Mathf.Clamp(value, 0f, 1f), nameof(MissileAccuracy)); }
    private float _meleePower = 0.5f, _missileAccuracy = 0.5f;

    public bool BuffsCollapsed { get => _buffsCollapsed; set => Set(ref _buffsCollapsed, value, nameof(BuffsCollapsed)); }
    /// <summary>Debuffs collapsed to one row, the overflow folded into a "+N" icon.</summary>
    public bool DebuffsCollapsed { get => _debuffsCollapsed; set => Set(ref _debuffsCollapsed, value, nameof(DebuffsCollapsed)); }
    /// <summary>Show spells from worn items (they never wear off) on the buff bar.</summary>
    public bool ShowItemSpells { get => _showItemSpells; set => Set(ref _showItemSpells, value, nameof(ShowItemSpells)); }

    /// <summary>Mouse-look radians per pixel: (yaw, pitch) multipliers including invert-Y.</summary>
    public Vector2 MouseLook => new(MouseLookBase * MouseSensitivity, MouseLookBase * MouseSensitivity * (InvertY ? -1 : 1));

    // ------------------------------------------------------------------ change plumbing

    private void Set<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        if (ReferenceEquals(this, _current)) Apply(name);
        Changed?.Invoke(name);
    }

    /// <summary>Restores one group's defaults ("video", "audio" or "interface"), or all with null.</summary>
    public void ResetToDefaults(string? group = null)
    {
        var d = new GameSettings();
        if (group is null or "video")
        {
            _windowMode = d._windowMode; _resolution = d._resolution; _vsync = d._vsync; _maxFps = d._maxFps; _showFps = d._showFps;
            _renderScale = d._renderScale; _msaa = d._msaa; _fxaa = d._fxaa; _shadows = d._shadows; _lighting = d._lighting;
            _viewDistance = d._viewDistance; _fov = d._fov; _dungeonBrightness = d._dungeonBrightness;
            _alwaysDaylight = d._alwaysDaylight; _weather = d._weather; _distanceFog = d._distanceFog;
        }
        if (group is null or "audio")
        {
            _masterVolume = d._masterVolume; _musicVolume = d._musicVolume; _effectsVolume = d._effectsVolume;
            _ambientVolume = d._ambientVolume; _uiVolume = d._uiVolume; _muteInBackground = d._muteInBackground;
        }
        if (group is null or "interface")
        {
            _uiScale = d._uiScale; _chatTimestamps = d._chatTimestamps; _chatTextSize = d._chatTextSize; _lockWindows = d._lockWindows; _showQuestStamps = d._showQuestStamps; _showNames = d._showNames; _showNpcNames = d._showNpcNames; _screenshotFolder = d._screenshotFolder;
            _mouseSensitivity = d._mouseSensitivity; _invertY = d._invertY; _cameraDistance = d._cameraDistance;
            _mouseSensitivity = d._mouseSensitivity; _invertZoomKeys = d._invertZoomKeys; _cameraDistance = d._cameraDistance;
            _barText = d._barText; _lowHealthWarning = d._lowHealthWarning; _buffIconSize = d._buffIconSize; _showItemSpells = d._showItemSpells;
            _debuffIconSize = d._debuffIconSize; _buffsPerRow = d._buffsPerRow; _debuffsPerRow = d._debuffsPerRow;
            _buffCompactTimers = d._buffCompactTimers; _debuffCompactTimers = d._debuffCompactTimers;
            _buffsCollapsed = d._buffsCollapsed; _debuffsCollapsed = d._debuffsCollapsed;
            _meleePower = d._meleePower; _missileAccuracy = d._missileAccuracy;
        }
        if (ReferenceEquals(this, _current)) ApplyAll();
        Changed?.Invoke("*");
    }

    // ------------------------------------------------------------------ applying

    private static Window? Root => (Engine.GetMainLoop() as SceneTree)?.Root;

    private static bool Headless => DisplayServer.GetName() == "headless";

    /// <summary>
    /// Applies everything the engine owns (window, vsync, fps cap, 3D scaling, AA, shadow atlas,
    /// UI scale, audio buses). Call once at startup. Game-side settings (FOV, view distance,
    /// camera, names) are read by their owners, which listen to <see cref="Changed"/>.
    /// </summary>
    /// <param name="includeWindow">False to leave the window mode and size alone (previews, movie writing).</param>
    public void ApplyAll(bool includeWindow = true)
    {
        EnsureBuses();
        if (includeWindow) ApplyWindow();
        foreach (var name in new[] { nameof(VSync), nameof(MaxFps), nameof(RenderScale), nameof(Msaa), nameof(Fxaa), nameof(Shadows), nameof(UiScale), nameof(MasterVolume) })
            Apply(name);
    }

    private void Apply(string name)
    {
        var root = Root;
        switch (name)
        {
            case nameof(WindowMode) or nameof(Resolution):
                ApplyWindow();
                break;
            case nameof(VSync):
                if (Headless) break;
                DisplayServer.WindowSetVsyncMode(VSync switch
                {
                    VSyncSetting.Off => DisplayServer.VSyncMode.Disabled,
                    VSyncSetting.Adaptive => DisplayServer.VSyncMode.Adaptive,
                    _ => DisplayServer.VSyncMode.Enabled,
                });
                break;
            case nameof(MaxFps):
                Engine.MaxFps = MaxFps;
                break;
            case nameof(RenderScale):
                if (root is null) break;
                root.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
                root.Scaling3DScale = RenderScale;
                break;
            case nameof(Msaa):
                if (root is null) break;
                root.Msaa3D = Msaa switch
                {
                    MsaaSetting.X2 => Viewport.Msaa.Msaa2X,
                    MsaaSetting.X4 => Viewport.Msaa.Msaa4X,
                    MsaaSetting.X8 => Viewport.Msaa.Msaa8X,
                    _ => Viewport.Msaa.Disabled,
                };
                break;
            case nameof(Fxaa):
                if (root is not null) root.ScreenSpaceAA = Fxaa ? Viewport.ScreenSpaceAAEnum.Fxaa : Viewport.ScreenSpaceAAEnum.Disabled;
                break;
            case nameof(Shadows):
                ApplyShadowAtlas(root);
                break;
            case nameof(UiScale):
                if (root is not null) root.ContentScaleFactor = UiScale;
                break;
            case nameof(MasterVolume) or nameof(MusicVolume) or nameof(EffectsVolume) or nameof(AmbientVolume) or nameof(UiVolume) or nameof(MuteInBackground):
                ApplyVolumes();
                break;
        }
    }

    private void ApplyWindow()
    {
        var window = Root;
        if (window is null || Headless) return;
        switch (WindowMode)
        {
            case WindowModeSetting.Windowed:
                window.Mode = Window.ModeEnum.Windowed;
                window.Borderless = false;
                var screen = DisplayServer.ScreenGetUsableRect(window.CurrentScreen).Size;
                var size = new Vector2I(Math.Min(Resolution.X, screen.X), Math.Min(Resolution.Y, screen.Y));
                if (size.X > 0 && size.Y > 0)
                {
                    window.Size = size;
                    window.MoveToCenter();
                }
                break;
            case WindowModeSetting.Borderless:
                window.Mode = Window.ModeEnum.Fullscreen; // Godot's fullscreen is a borderless window
                break;
            case WindowModeSetting.Fullscreen:
                window.Mode = Window.ModeEnum.ExclusiveFullscreen;
                break;
        }
    }

    private void ApplyShadowAtlas(Window? root)
    {
        int directional = Shadows switch { ShadowSetting.Low => 1024, ShadowSetting.High => 4096, _ => 2048 };
        RenderingServer.DirectionalShadowAtlasSetSize(directional, true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(Shadows switch
        {
            ShadowSetting.Low => RenderingServer.ShadowQuality.Hard,
            ShadowSetting.High => RenderingServer.ShadowQuality.SoftMedium,
            _ => RenderingServer.ShadowQuality.SoftLow,
        });
        if (root is not null)
            root.PositionalShadowAtlasSize = Shadows switch { ShadowSetting.Off => 0, ShadowSetting.Low => 1024, ShadowSetting.High => 4096, _ => 2048 };
    }

    /// <summary>
    /// Points a light at the shadow setting: off disables its shadows; for the sun, quality picks
    /// the cascade split and distance. Call it where the light is made, and again on Changed("Shadows").
    /// </summary>
    public void ApplyToLight(Light3D light)
    {
        light.ShadowEnabled = Shadows != ShadowSetting.Off;
        if (light is DirectionalLight3D sun)
        {
            sun.DirectionalShadowMode = Shadows == ShadowSetting.Low
                ? DirectionalLight3D.ShadowMode.Orthogonal
                : DirectionalLight3D.ShadowMode.Parallel4Splits;
            sun.DirectionalShadowMaxDistance = Shadows switch { ShadowSetting.Low => 80f, ShadowSetting.High => 250f, _ => 150f };
            // The sharpest part covers the player and what is near (10 m, then 30), whatever the distance.
            sun.DirectionalShadowSplit1 = 10f / sun.DirectionalShadowMaxDistance;
            sun.DirectionalShadowSplit2 = 30f / sun.DirectionalShadowMaxDistance;
            sun.DirectionalShadowSplit3 = 0.36f;
        }
    }

    /// <summary>The linear volume for a bus name (see <see cref="Buses"/>).</summary>
    public float VolumeOf(string bus) => bus switch
    {
        Buses.Master => MasterVolume,
        Buses.Music => MusicVolume,
        Buses.Effects => EffectsVolume,
        Buses.Ambient => AmbientVolume,
        Buses.Ui => UiVolume,
        _ => 1f,
    };

    /// <summary>Adds any missing bus (normally they come from res://default_bus_layout.tres).</summary>
    public static void EnsureBuses()
    {
        foreach (var name in Buses.All)
        {
            if (AudioServer.GetBusIndex(name) >= 0) continue;
            AudioServer.AddBus();
            int index = AudioServer.BusCount - 1;
            AudioServer.SetBusName(index, name);
            AudioServer.SetBusSend(index, Buses.Master);
        }
    }

    private void ApplyVolumes()
    {
        EnsureBuses();
        foreach (var name in Buses.All)
        {
            int index = AudioServer.GetBusIndex(name);
            if (index < 0) continue;
            float linear = VolumeOf(name);
            bool silenced = name == Buses.Master && MuteInBackground && InBackground;
            AudioServer.SetBusMute(index, linear <= 0.001f || silenced);
            AudioServer.SetBusVolumeDb(index, Mathf.LinearToDb(Math.Max(linear, 0.0001f)));
        }
    }

    // ------------------------------------------------------------------ persistence

    public static GameSettings Load()
    {
        var s = new GameSettings();
        var c = new ConfigFile();
        if (c.Load(FilePath) != Error.Ok) return s;

        s._windowMode = Enum<WindowModeSetting>(c, "video", "window_mode", s._windowMode);
        s._resolution = new Vector2I((int)c.GetValue("video", "width", s._resolution.X), (int)c.GetValue("video", "height", s._resolution.Y));
        s._vsync = Enum<VSyncSetting>(c, "video", "vsync", s._vsync);
        s._maxFps = Math.Max(0, (int)c.GetValue("video", "max_fps", s._maxFps));
        s._showFps = (bool)c.GetValue("video", "show_fps", s._showFps);
        s._renderScale = Mathf.Clamp((float)c.GetValue("video", "render_scale", s._renderScale), 0.5f, 1f);
        s._msaa = Enum<MsaaSetting>(c, "video", "msaa", s._msaa);
        s._fxaa = (bool)c.GetValue("video", "fxaa", s._fxaa);
        s._shadows = Enum<ShadowSetting>(c, "video", "shadows", s._shadows);
        s._lighting = Enum<LightingSetting>(c, "video", "lighting", s._lighting);
        s._viewDistance = Math.Clamp((int)c.GetValue("video", "view_distance", s._viewDistance), 1, 6);
        s._fov = Mathf.Clamp((float)c.GetValue("video", "fov", s._fov), 45f, 100f);
        s._dungeonBrightness = Mathf.Clamp((float)c.GetValue("video", "dungeon_brightness", s._dungeonBrightness), 0.4f, 2.5f);
        s._alwaysDaylight = (bool)c.GetValue("video", "always_daylight", s._alwaysDaylight);
        s._weather = (bool)c.GetValue("video", "weather", s._weather);
        s._distanceFog = (bool)c.GetValue("video", "distance_fog", s._distanceFog);

        s._masterVolume = Volume(c, "master", s._masterVolume);
        s._musicVolume = Volume(c, "music", s._musicVolume);
        s._effectsVolume = Volume(c, "effects", s._effectsVolume);
        s._ambientVolume = Volume(c, "ambient", s._ambientVolume);
        s._uiVolume = Volume(c, "ui", s._uiVolume);
        s._muteInBackground = (bool)c.GetValue("audio", "mute_in_background", s._muteInBackground);

        s._uiScale = Mathf.Clamp((float)c.GetValue("interface", "ui_scale", s._uiScale), 0.75f, 1.5f);
        s._chatTimestamps = (bool)c.GetValue("interface", "chat_timestamps", s._chatTimestamps);
        s._chatTextSize = Math.Clamp((int)c.GetValue("interface", "chat_text_size", s._chatTextSize), MinChatTextSize, MaxChatTextSize);
        s._lockWindows = (bool)c.GetValue("interface", "lock_windows", s._lockWindows);
        s._showQuestStamps = (bool)c.GetValue("interface", "show_quest_stamps", s._showQuestStamps);
        s._showNames = (bool)c.GetValue("interface", "show_names", s._showNames);
        s._showNpcNames = (bool)c.GetValue("interface", "show_npc_names", s._showNpcNames);
        s._profileFolder = (string)c.GetValue("interface", "profile_folder", s._profileFolder);
        s._screenshotFolder = (string)c.GetValue("interface", "screenshot_folder", s._screenshotFolder);
        s._mouseSensitivity = Mathf.Clamp((float)c.GetValue("interface", "mouse_sensitivity", s._mouseSensitivity), 0.1f, 3f);
        s._invertY = (bool)c.GetValue("interface", "invert_y", s._invertY);
        s._invertZoomKeys = (bool)c.GetValue("interface", "invert_zoom_keys", s._invertZoomKeys);
        s._cameraDistance = Mathf.Clamp((float)c.GetValue("interface", "camera_distance", s._cameraDistance), 3f, 60f);
        s._barText = Enum<BarTextSetting>(c, "interface", "bar_text", s._barText);
        s._bagSort = Enum<AcClient.Core.World.Inventory.BagSort>(c, "interface", "bag_sort", s._bagSort);
        s._componentsOpen = (bool)c.GetValue("interface", "components_open", s._componentsOpen);
        s._lowHealthWarning = (bool)c.GetValue("interface", "low_health_warning", s._lowHealthWarning);
        s._buffIconSize = Math.Clamp((int)c.GetValue("interface", "buff_icon_size", s._buffIconSize), MinBuffIconSize, MaxBuffIconSize);
        // Older files had one size for both; debuffs follow it until they get their own.
        s._debuffIconSize = Math.Clamp((int)c.GetValue("interface", "debuff_icon_size", s._buffIconSize), MinBuffIconSize, MaxBuffIconSize);
        s._buffsPerRow = Math.Clamp((int)c.GetValue("interface", "buffs_per_row", s._buffsPerRow), MinBuffsPerRow, MaxBuffsPerRow);
        s._debuffsPerRow = Math.Clamp((int)c.GetValue("interface", "debuffs_per_row", s._debuffsPerRow), MinBuffsPerRow, MaxBuffsPerRow);
        s._buffCompactTimers = (bool)c.GetValue("interface", "buff_compact_timers", s._buffCompactTimers);
        s._debuffCompactTimers = (bool)c.GetValue("interface", "debuff_compact_timers", s._debuffCompactTimers);
        s._buffsCollapsed = (bool)c.GetValue("interface", "buffs_collapsed", s._buffsCollapsed);
        s._meleePower = Mathf.Clamp((float)c.GetValue("interface", "melee_power", s._meleePower), 0f, 1f);
        s._missileAccuracy = Mathf.Clamp((float)c.GetValue("interface", "missile_accuracy", s._missileAccuracy), 0f, 1f);
        s._debuffsCollapsed = (bool)c.GetValue("interface", "debuffs_collapsed", s._debuffsCollapsed);
        s._showItemSpells = (bool)c.GetValue("interface", "show_item_spells", s._showItemSpells);
        return s;
    }

    private static T Enum<T>(ConfigFile c, string section, string key, T fallback) where T : struct, System.Enum =>
        System.Enum.TryParse<T>((string)c.GetValue(section, key, fallback.ToString()), true, out var v) ? v : fallback;

    private static float Volume(ConfigFile c, string key, float fallback) => Mathf.Clamp((float)c.GetValue("audio", key, fallback), 0f, 1f);

    /// <summary>Writes the three sections, keeping whatever else settings.cfg holds.</summary>
    public void Save()
    {
        var c = new ConfigFile();
        c.Load(FilePath); // keep [server]/[client]; a missing file is fine
        c.SetValue("video", "window_mode", WindowMode.ToString());
        c.SetValue("video", "width", Resolution.X);
        c.SetValue("video", "height", Resolution.Y);
        c.SetValue("video", "vsync", VSync.ToString());
        c.SetValue("video", "max_fps", MaxFps);
        c.SetValue("video", "show_fps", ShowFps);
        c.SetValue("video", "render_scale", RenderScale);
        c.SetValue("video", "msaa", Msaa.ToString());
        c.SetValue("video", "fxaa", Fxaa);
        c.SetValue("video", "shadows", Shadows.ToString());
        c.SetValue("video", "lighting", Lighting.ToString());
        c.SetValue("video", "view_distance", ViewDistance);
        c.SetValue("video", "fov", Fov);
        c.SetValue("video", "dungeon_brightness", DungeonBrightness);
        c.SetValue("video", "always_daylight", AlwaysDaylight);
        c.SetValue("video", "weather", Weather);
        c.SetValue("video", "distance_fog", DistanceFog);

        c.SetValue("audio", "master", MasterVolume);
        c.SetValue("audio", "music", MusicVolume);
        c.SetValue("audio", "effects", EffectsVolume);
        c.SetValue("audio", "ambient", AmbientVolume);
        c.SetValue("audio", "ui", UiVolume);
        c.SetValue("audio", "mute_in_background", MuteInBackground);

        c.SetValue("interface", "ui_scale", UiScale);
        c.SetValue("interface", "chat_timestamps", ChatTimestamps);
        c.SetValue("interface", "chat_text_size", ChatTextSize);
        c.SetValue("interface", "lock_windows", LockWindows);
        c.SetValue("interface", "show_quest_stamps", ShowQuestStamps);
        c.SetValue("interface", "show_names", ShowNames);
        c.SetValue("interface", "show_npc_names", ShowNpcNames);
        c.SetValue("interface", "profile_folder", ProfileFolder);
        c.SetValue("interface", "screenshot_folder", ScreenshotFolder);
        c.SetValue("interface", "mouse_sensitivity", MouseSensitivity);
        c.SetValue("interface", "invert_y", InvertY);
        c.SetValue("interface", "invert_zoom_keys", InvertZoomKeys);
        c.SetValue("interface", "camera_distance", CameraDistance);
        c.SetValue("interface", "bar_text", BarText.ToString());
        c.SetValue("interface", "bag_sort", BagSort.ToString());
        c.SetValue("interface", "components_open", ComponentsOpen);
        c.SetValue("interface", "low_health_warning", LowHealthWarning);
        c.SetValue("interface", "buff_icon_size", BuffIconSize);
        c.SetValue("interface", "show_item_spells", ShowItemSpells);
        c.SetValue("interface", "debuff_icon_size", DebuffIconSize);
        c.SetValue("interface", "buffs_per_row", BuffsPerRow);
        c.SetValue("interface", "debuffs_per_row", DebuffsPerRow);
        c.SetValue("interface", "buff_compact_timers", BuffCompactTimers);
        c.SetValue("interface", "debuff_compact_timers", DebuffCompactTimers);
        c.SetValue("interface", "buffs_collapsed", BuffsCollapsed);
        c.SetValue("interface", "melee_power", MeleePower);
        c.SetValue("interface", "missile_accuracy", MissileAccuracy);
        c.SetValue("interface", "debuffs_collapsed", DebuffsCollapsed);
        c.Save(FilePath);
    }
}
