using AcClient.Core.Dat;
using AcClient.Core.Dat.Sound;
using Godot;

namespace Virindi.Audio;

/// <summary>
/// The original client's interface sounds (its sound table 0x2000004B), on the interface volume:
/// the click of a button and of a slider let go, an icon picked up, dropped, or let go where it
/// can't go, a new target, a line of warning, a question, and going into and out of a portal.
/// Buttons, sliders and drags are noticed here for every window; the rest is played with
/// <see cref="Play"/>. One in the scene, from the login screen on. Main thread only.
/// </summary>
public partial class UiSounds : Node
{
    private const uint Table = 0x2000004B;
    /// <summary>The same sound again sooner than this is left out (a run of the same error).</summary>
    private const ulong Apart = 80, WarningsApart = 700;

    private static UiSounds? _instance;

    private readonly Func<DatDatabase?> _portal;
    private readonly AudioStreamPlayer[] _voices = new AudioStreamPlayer[6];
    private readonly Dictionary<SoundType, (AudioStream? Stream, float Volume)> _sounds = new();
    private readonly Dictionary<SoundType, ulong> _last = new();
    private SoundLibrary? _library;
    private bool _onSlider;

    public UiSounds(Func<DatDatabase?> portal)
    {
        _portal = portal;
        Name = "UiSounds";
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>"--ui-sounds" on the command line: says each sound as it plays.</summary>
    private static readonly bool Tell = OS.GetCmdlineUserArgs().Contains("--ui-sounds");

    /// <summary>Plays an interface sound; nothing when the dats aren't open or have no such sound.</summary>
    public static void Play(SoundType sound) => _instance?.PlayNow(sound);

    public override void _EnterTree() => _instance = this;

    public override void _ExitTree()
    {
        if (_instance == this) _instance = null;
    }

    public override void _Ready()
    {
        for (int i = 0; i < _voices.Length; i++) AddChild(_voices[i] = new AudioStreamPlayer { Name = $"Voice{i}", Bus = GameSettings.Buses.Ui });
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
        if (!click.Pressed)
        {
            if (_onSlider) PlayNow(SoundType.UiReleaseSlider);
            _onSlider = false;
            return;
        }
        var under = GetViewport().GuiGetHoveredControl();
        if (under is BaseButton { Disabled: false }) PlayNow(SoundType.UiButtonPress);
        _onSlider = under is Slider { Editable: true };
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragBegin) PlayNow(SoundType.UiIconPickUp);
        else if (what == NotificationDragEnd) PlayNow(GetViewport().GuiIsDragSuccessful() ? SoundType.UiIconSuccessfulDrop : SoundType.UiIconInvalidDrop);
    }

    private void PlayNow(SoundType sound)
    {
        ulong now = Time.GetTicksMsec();
        ulong apart = sound == SoundType.UiTransientMessage ? WarningsApart : Apart;
        if (_last.TryGetValue(sound, out ulong last) && now - last < apart) return;
        if (Find(sound) is not { Stream: { } stream } found) return;
        _last[sound] = now;
        if (Tell) GD.Print($"UISOUND {sound}");
        var voice = _voices.FirstOrDefault(v => !v.Playing) ?? _voices[0];
        voice.Stream = stream;
        voice.VolumeDb = Mathf.LinearToDb(MathF.Max(found.Volume, 1e-4f));
        voice.Play();
    }

    private (AudioStream? Stream, float Volume) Find(SoundType sound)
    {
        if (_sounds.TryGetValue(sound, out var known)) return known;
        if (_library is null)
        {
            if (_portal() is not { } portal) return default; // not open yet
            _library = new SoundLibrary(portal);
        }
        // Each of these has one wave, always played.
        var entry = _library.GetSoundTable(Table)?.Pick(sound, 0);
        var stream = entry is { } e && _library.GetWave(e.WaveId) is { } wave ? WaveStreams.Create(wave, loop: false) : null;
        return _sounds[sound] = (stream, entry?.Volume ?? 0);
    }
}
