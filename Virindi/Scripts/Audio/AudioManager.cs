using System.Collections.Concurrent;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Sound;
using AcClient.Core.World;
using Godot;

namespace Virindi.Audio;

/// <summary>
/// Plays the game's sounds from the dats: object sounds through a pool of positional players,
/// interface and own-character sounds through a pool of flat ones, and the landscape's ambient
/// loops and random calls for the ground under the player. Waves are decoded once and cached.
/// Add it to the scene once; everything else talks to <see cref="Instance"/>. Main thread only,
/// except <see cref="OnServerSound"/>, which may be called from any thread.
/// </summary>
public partial class AudioManager : Node
{
    private const int PositionalVoices = 32;
    private const int FlatVoices = 12;
    private const float MaxHearing = 60f;

    private readonly Random _random = new();
    private readonly Dictionary<uint, AudioStream?> _streams = new();
    private readonly Dictionary<uint, AudioStream?> _loops = new();
    private readonly Voice3D[] _voices3D = new Voice3D[PositionalVoices];
    private readonly Voice2D[] _voices2D = new Voice2D[FlatVoices];
    private readonly ConcurrentQueue<(uint Guid, uint Sound, float Volume)> _serverSounds = new();
    private readonly AmbientPlayer _ambient;
    private readonly Func<uint, Setup?>? _setups;
    private long _tick;

    /// <param name="library">Sound files, usually <c>new SoundLibrary(dats.Portal)</c>.</param>
    /// <param name="setups">Setup lookup (for an object's default sound table); optional.</param>
    public AudioManager(SoundLibrary library, Func<uint, Setup?>? setups = null)
    {
        Library = library;
        _setups = setups;
        Name = "Audio";
        _ambient = new AmbientPlayer(this);
    }

    /// <summary>The manager in the scene, or null before one is added.</summary>
    public static AudioManager? Instance { get; private set; }

    public SoundLibrary Library { get; }

    /// <summary>Says each wave as it starts playing, for checks.</summary>
    public bool Tell { get; init; }

    /// <summary>Overall loudness, 0..1.</summary>
    public float MasterVolume { get; set; } = 0.8f;
    /// <summary>Loudness of the landscape ambience relative to everything else, 0..1.</summary>
    public float AmbientVolume { get; set; } = 0.6f;

    /// <summary>Finds an object's node and sound table by guid, for server sounds (set by the world screen).</summary>
    public Func<uint, (Node3D? Node, uint SoundTable)>? ObjectLookup { get; set; }
    /// <summary>The player's guid: its sounds play flat (not positioned), as heard from inside the character.</summary>
    public uint? PlayerGuid { get; set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        for (int i = 0; i < _voices3D.Length; i++)
        {
            var player = new AudioStreamPlayer3D
            {
                Name = $"Voice3D{i}",
                UnitSize = 6f,
                MaxDistance = MaxHearing,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
                PanningStrength = 0.8f,
                Bus = GameSettings.Buses.Effects,
            };
            AddChild(player);
            _voices3D[i] = new Voice3D(player);
        }
        for (int i = 0; i < _voices2D.Length; i++)
        {
            var player = new AudioStreamPlayer { Name = $"Voice2D{i}", Bus = GameSettings.Buses.Effects };
            AddChild(player);
            _voices2D[i] = new Voice2D(player);
        }
        AddChild(_ambient);
    }

    public override void _Process(double delta)
    {
        while (_serverSounds.TryDequeue(out var s)) PlayServerSound(s.Guid, s.Sound, s.Volume);

        // Keep sounds on the objects that made them.
        foreach (var v in _voices3D)
        {
            if (v.Emitter is null || !v.Player.Playing) continue;
            if (IsInstanceValid(v.Emitter)) v.Player.GlobalPosition = v.Emitter.GlobalPosition;
            else v.Emitter = null;
        }
    }

    // ------------------------------------------------------------------ public API

    /// <summary>A server Sound message (GameClient.SoundPlayed). Safe from any thread.</summary>
    public void OnServerSound(uint guid, uint sound, float volume) => _serverSounds.Enqueue((guid, sound, volume));

    /// <summary>Plays an object's sound by guid (looked up through <see cref="ObjectLookup"/>).</summary>
    public bool PlaySound(uint guid, SoundType type, float volume = 1f)
    {
        if (ObjectLookup?.Invoke(guid) is not { } found || found.SoundTable == 0) return false;
        if (guid == PlayerGuid || found.Node is null) return PlaySound2D(found.SoundTable, type, volume);
        return PlaySound(found.Node, found.SoundTable, type, volume);
    }

    /// <summary>Plays a sound from a sound table at a node, following it while it plays.</summary>
    public bool PlaySound(Node3D emitter, uint soundTable, SoundType type, float volume = 1f) =>
        Resolve(soundTable, type) is { } r && PlayAt(r.Wave.Id, r.Volume * volume, emitter, emitter.GlobalPosition);

    /// <summary>Plays a sound from a sound table at a fixed place (Godot coordinates).</summary>
    public bool PlaySound(Vector3 position, uint soundTable, SoundType type, float volume = 1f) =>
        Resolve(soundTable, type) is { } r && PlayAt(r.Wave.Id, r.Volume * volume, null, position);

    /// <summary>Plays a sound from a sound table without position (interface, own character).</summary>
    public bool PlaySound2D(uint soundTable, SoundType type, float volume = 1f) =>
        Resolve(soundTable, type) is { } r && PlayFlat(r.Wave.Id, r.Volume * volume);

    /// <summary>Plays a Wave (0x0A) directly: at a node or place if given, otherwise flat.</summary>
    public bool PlayWave(uint waveId, float volume = 1f, Node3D? emitter = null, Vector3? position = null)
    {
        if (emitter is not null) return PlayAt(waveId, volume, emitter, emitter.GlobalPosition);
        if (position is { } p) return PlayAt(waveId, volume, null, p);
        return PlayFlat(waveId, volume);
    }

    /// <summary>
    /// Plays the sound hooks an animation just passed (from <see cref="SoundHookTracker.Update"/>),
    /// on the object's node with its sound table. <paramref name="flat"/> plays them unpositioned
    /// (the player's own footsteps).
    /// </summary>
    public void OnAnimationHooks(Node3D emitter, uint soundTable, IReadOnlyList<SoundHook> hooks, bool flat = false)
    {
        foreach (var h in hooks)
        {
            switch (h.Kind)
            {
                case SoundHookKind.Table when flat: PlaySound2D(soundTable, h.SoundType); break;
                case SoundHookKind.Table: PlaySound(emitter, soundTable, h.SoundType); break;
                case SoundHookKind.Wave: PlayWave(h.Id, 1f, flat ? null : emitter); break;
                case SoundHookKind.TweakedWave when _random.NextDouble() < h.Probability:
                    PlayWave(h.Id, h.Volume, flat ? null : emitter);
                    break;
            }
        }
    }

    /// <summary>A tracker for one animated object, reading hooks from this manager's library.</summary>
    public SoundHookTracker CreateTracker() => new(Library.GetHooks);

    /// <summary>The sound table an object uses: its own (physics description) or its Setup's default; 0 if none.</summary>
    public uint SoundTableFor(WorldObject obj) =>
        obj.SoundTableId != 0 ? obj.SoundTableId
        : obj.SetupId >> 24 == 0x02 && _setups?.Invoke(obj.SetupId) is { } setup ? setup.DefaultSoundTable : 0;

    /// <summary>Sets the ambience for the player's position (call every second or so). Indoors is silent.</summary>
    public void UpdateAmbience(Position player, Func<int, int, Landblock?> landblocks)
    {
        if (player.IsIndoors || Library.Ambience is not { } amb || landblocks(player.LandblockX, player.LandblockY) is not { } block)
        {
            _ambient.SetAmbience(null);
            return;
        }
        _ambient.SetAmbience(amb.At(block, player.Local.X, player.Local.Y));
    }

    /// <summary>Sets the ambience directly (null for silence).</summary>
    public void SetAmbience(AmbientSet? set) => _ambient.SetAmbience(set);

    /// <summary>Stops every sound, ambience included.</summary>
    public void StopAll()
    {
        foreach (var v in _voices3D) { v.Player.Stop(); v.Emitter = null; }
        foreach (var v in _voices2D) v.Player.Stop();
        _ambient.SetAmbience(null);
    }

    // ------------------------------------------------------------------ playback

    internal (Wave Wave, float Volume)? Resolve(uint soundTable, SoundType type) =>
        Library.Resolve(soundTable, type, _random) is { } r ? (r.Wave, r.Volume) : null;

    internal Random Rng => _random;

    internal float ToDb(float linear) => Mathf.LinearToDb(Math.Max(linear * MasterVolume, 1e-4f));

    private bool PlayAt(uint waveId, float volume, Node3D? emitter, Vector3 position)
    {
        if (GetStream(waveId) is not { } stream) return false;
        if (GetViewport()?.GetCamera3D() is { } camera && camera.GlobalPosition.DistanceTo(position) > MaxHearing) return false;
        var v = Pick(_voices3D);
        v.Player.Stop();
        v.Player.Stream = stream;
        v.Player.VolumeDb = ToDb(volume);
        v.Player.GlobalPosition = position;
        v.Emitter = emitter;
        v.Started = ++_tick;
        v.Player.Play();
        if (Tell) GD.Print($"sound: wave {waveId:X8} at {v.Player.VolumeDb:0.0} dB, playing {v.Player.Playing}");
        return true;
    }

    private bool PlayFlat(uint waveId, float volume)
    {
        if (GetStream(waveId) is not { } stream) return false;
        var v = Pick(_voices2D);
        v.Player.Stop();
        v.Player.Stream = stream;
        v.Player.VolumeDb = ToDb(volume);
        v.Started = ++_tick;
        v.Player.Play();
        return true;
    }

    /// <summary>A free voice, or the one that has been playing longest.</summary>
    private static T Pick<T>(T[] voices) where T : Voice
    {
        T oldest = voices[0];
        foreach (var v in voices)
        {
            if (!v.Playing) return v;
            if (v.Started < oldest.Started) oldest = v;
        }
        return oldest;
    }

    /// <summary>The decoded stream for a wave (cached), or null if it cannot be played.</summary>
    public AudioStream? GetStream(uint waveId) => GetCached(_streams, waveId, loop: false);

    /// <summary>The wave as an endlessly looping stream (cached separately), for ambient loops.</summary>
    internal AudioStream? GetLoopingStream(uint waveId) => GetCached(_loops, waveId, loop: true);

    private AudioStream? GetCached(Dictionary<uint, AudioStream?> cache, uint waveId, bool loop)
    {
        if (cache.TryGetValue(waveId, out var cached)) return cached;
        var stream = Library.GetWave(waveId) is { } wave ? WaveStreams.Create(wave, loop) : null;
        if (stream is null) GD.PushWarning($"Wave 0x{waveId:X8} cannot be played.");
        cache[waveId] = stream;
        return stream;
    }

    private void PlayServerSound(uint guid, uint sound, float volume) =>
        PlaySound(guid, (SoundType)sound, volume <= 0 ? 1f : volume);

    private abstract class Voice
    {
        public long Started;
        public abstract bool Playing { get; }
    }

    private sealed class Voice3D(AudioStreamPlayer3D player) : Voice
    {
        public AudioStreamPlayer3D Player { get; } = player;
        public Node3D? Emitter;
        public override bool Playing => Player.Playing;
    }

    private sealed class Voice2D(AudioStreamPlayer player) : Voice
    {
        public AudioStreamPlayer Player { get; } = player;
        public override bool Playing => Player.Playing;
    }
}
