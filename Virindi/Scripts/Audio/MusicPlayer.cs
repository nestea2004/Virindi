using System.Threading.Tasks;
using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Audio;

/// <summary>
/// Plays the player's own music (retail had none): MP3, OGG and WAV files from user://music, one
/// folder per <see cref="MusicPlace"/>. Files loose in user://music play anywhere that has no
/// folder music of its own. Changes of place fade over, and a track cut short by a fight or a
/// visit goes on where it stopped. The Music slider in the options sets the loudness. Lives as
/// long as the game, across screens. Main thread only.
/// </summary>
public partial class MusicPlayer : Node
{
    public const string Folder = "user://music";
    private const double FadeSeconds = 2.5, LookAgain = 5;
    private const long LargestFile = 200L << 20;

    private sealed record Track(string File, AudioStream Stream);

    private readonly MusicMood _mood = new();
    private readonly Dictionary<string, MusicDeck> _decks = new();
    private readonly Dictionary<string, (Track Track, float At)> _paused = new();
    private readonly HashSet<string> _bad = new();
    private AudioStreamPlayer _now = null!, _old = null!;
    private Track? _track;
    private string? _folder; // the one playing or loading
    private (string Folder, string File, Task<byte[]?> Bytes)? _loading;
    private MusicPlace _place = MusicPlace.Login;
    private double _clock, _lookAt, _fadeIn = 1, _fadeOut = 1;
    private bool _placed;

    public static MusicPlayer? Instance { get; private set; }

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        Name = "Music";
        GameSettings.EnsureBuses();
        AddChild(_now = new AudioStreamPlayer { Bus = GameSettings.Buses.Music });
        AddChild(_old = new AudioStreamPlayer { Bus = GameSettings.Buses.Music });
        MakeFolders();
    }

    /// <summary>Where the player is now.</summary>
    public void At(MusicPlace place) { _place = place; _placed = false; }

    /// <summary>The player hit or was hit.</summary>
    public void Fought() => _mood.Fought(_clock);

    /// <summary>Opens the music folder in the file manager.</summary>
    public static void OpenFolder()
    {
        MakeFolders();
        OS.ShellOpen(ProjectSettings.GlobalizePath(Folder));
    }

    /// <summary>The /music command: what is playing, or with "next" another track.</summary>
    public string Command(string rest)
    {
        if (rest.Trim().Equals("folder", StringComparison.OrdinalIgnoreCase)) { OpenFolder(); return "Opened the music folder."; }
        if (!On) return "Music is turned down to nothing: raise the Music slider in Options, Audio.";
        if (rest.Trim().Equals("next", StringComparison.OrdinalIgnoreCase))
        {
            if (Choose() is not { } folder) return Nothing;
            Load(folder);
            return _loading is { } l ? $"Next: {Title(l.File)}" : Nothing;
        }
        return _track is { } t && _now.Playing ? $"Playing {Title(t.File)}. /music next for another, /music folder for your files."
            : _loading is { } loading ? $"Opening {Title(loading.File)}." : Nothing;
    }

    private const string Nothing = "No music for this place. Put MP3, OGG or WAV files in the music folder: /music folder opens it.";
    private static string Title(string file) => System.IO.Path.GetFileNameWithoutExtension(file);
    private static bool On => GameSettings.Current.MusicVolume > 0.001f;

    /// <summary>For checks: the track playing, or null.</summary>
    internal string? Playing => _now.Playing ? _track?.File : null;
    internal float Position => _now.GetPlaybackPosition();

    public override void _Process(double delta)
    {
        _clock += delta;
        Fade(delta);
        _mood.At(_place, _clock);
        if (!_placed && _mood.Place == _place) { _placed = true; _lookAt = 0; }
        if (_loading is { Bytes.IsCompleted: true }) Loaded();

        if (!On) { if (_folder is not null) Change(null); return; }
        // The folders are looked at when something changes, a track ends, or now and then while silent.
        bool ended = _folder is not null && _loading is null && !_now.Playing;
        if (_clock < _lookAt && !ended) return;
        _lookAt = _clock + (_folder is null ? LookAgain : 0.5);
        string? folder = Choose();
        if (folder != _folder) Change(folder);
        else if (ended && folder is not null) Load(folder);
    }

    /// <summary>The folder to play from: the fight's, the place's, or the loose files; null when all are empty.</summary>
    private string? Choose()
    {
        if (_mood.Fighting(_clock) && Tracks(nameof(MusicPlace.Combat)).Count > 0) return nameof(MusicPlace.Combat);
        string place = _mood.Place.ToString();
        return Tracks(place).Count > 0 ? place : Tracks("").Count > 0 ? "" : null;
    }

    private List<string> Tracks(string folder)
    {
        try
        {
            string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath(Folder), folder);
            if (!System.IO.Directory.Exists(path)) return [];
            return System.IO.Directory.EnumerateFiles(path)
                .Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".mp3" or ".ogg" or ".wav" && !_bad.Contains(f)).ToList();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return []; }
    }

    private void Change(string? folder)
    {
        if (_folder is { } was && _track is { } t && _now.Playing) _paused[was] = (t, _now.GetPlaybackPosition());
        _folder = folder;
        _loading = null;
        if (folder is null) { FadeAway(); return; }
        if (_paused.Remove(folder, out var before)) Play(before.Track, before.At);
        else Load(folder);
    }

    private void Load(string folder)
    {
        if (!_decks.TryGetValue(folder, out var deck)) _decks[folder] = deck = new MusicDeck(new Random());
        _folder = folder;
        if (deck.Next(Tracks(folder)) is not { } file) { _folder = null; FadeAway(); return; }
        _loading = (folder, file, Task.Run(() =>
        {
            try { return new System.IO.FileInfo(file).Length > LargestFile ? null : System.IO.File.ReadAllBytes(file); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return null; }
        }));
    }

    private void Loaded()
    {
        var (_, file, bytes) = _loading!.Value;
        _loading = null;
        AudioStream? stream = bytes.Result is { Length: > 0 } data ? System.IO.Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".mp3" => new AudioStreamMP3 { Data = data },
            ".ogg" => AudioStreamOggVorbis.LoadFromBuffer(data),
            _ => AudioStreamWav.LoadFromBuffer(data),
        } : null;
        if (stream is null || stream.GetLength() <= 0)
        {
            GD.PushWarning($"Music: {System.IO.Path.GetFileName(file)} can't be played.");
            _bad.Add(file); // the next look picks another
            FadeAway();
            _lookAt = 0;
            return;
        }
        Play(new Track(file, stream), 0);
    }

    private void Play(Track track, float at)
    {
        FadeAway();
        _track = track;
        _now.Stream = track.Stream;
        _fadeIn = 0;
        _now.VolumeDb = -80;
        _now.Play(at);
    }

    /// <summary>What plays now fades out on the second player, leaving the first free.</summary>
    private void FadeAway()
    {
        if (!_now.Playing) return;
        _old.Stop();
        (_now, _old) = (_old, _now);
        _fadeOut = _fadeIn; // one that had only just begun fades from there
        _track = null;
    }

    private void Fade(double delta)
    {
        if (_now.Playing && _fadeIn < 1)
        {
            _fadeIn = Math.Min(1, _fadeIn + delta / FadeSeconds);
            _now.VolumeDb = Mathf.LinearToDb((float)Math.Max(0.0001, _fadeIn));
        }
        if (!_old.Playing) return;
        _fadeOut -= delta / FadeSeconds;
        if (_fadeOut <= 0) { _old.Stop(); _old.Stream = null; }
        else _old.VolumeDb = Mathf.LinearToDb((float)_fadeOut);
    }

    private static void MakeFolders()
    {
        try
        {
            string root = ProjectSettings.GlobalizePath(Folder);
            foreach (string name in Enum.GetNames<MusicPlace>()) System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, name));
            string note = System.IO.Path.Combine(root, "Read me.txt");
            if (!System.IO.File.Exists(note)) System.IO.File.WriteAllText(note, Note);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { GD.PushWarning($"Music folder: {e.Message}"); }
    }

    private const string Note = """
        Put your own music here: MP3, OGG or WAV files.

        Login        the login, character select and character creation screens
        Town         in and around towns
        Wilderness   everywhere else outdoors
        Dungeon      in dungeons
        Combat       while you are fighting

        Files placed here, beside the folders, play wherever that place's own folder is empty.
        Without combat music, the place's music simply carries on through a fight.
        New files are found without restarting. The loudness is the Music slider in Options, Audio.
        """;
}
