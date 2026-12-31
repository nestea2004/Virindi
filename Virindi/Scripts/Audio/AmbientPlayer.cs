using AcClient.Core.Dat.Sound;
using Godot;

namespace Virindi.Audio;

/// <summary>
/// Plays one region ambient set: its continuous sounds as fading loops, and its random sounds
/// (birds, wind, surf) each on its own timer, firing with the set's chance when due.
/// </summary>
internal sealed partial class AmbientPlayer : Node
{
    private const float FadeSeconds = 1.5f;

    private readonly AudioManager _audio;
    private readonly List<Loop> _loops = new();
    private readonly List<Caller> _callers = new();
    private readonly AudioStreamPlayer[] _oneShots = new AudioStreamPlayer[4];
    private AmbientSet? _set;

    public AmbientPlayer(AudioManager audio)
    {
        _audio = audio;
        Name = "Ambience";
    }

    public override void _Ready()
    {
        for (int i = 0; i < _oneShots.Length; i++) AddChild(_oneShots[i] = new AudioStreamPlayer { Name = $"Call{i}", Bus = GameSettings.Buses.Ambient });
    }

    /// <summary>Switches to another ambient set (null for silence), fading the old loops out.</summary>
    public void SetAmbience(AmbientSet? set)
    {
        if (set == _set || (set is not null && _set is not null && set.Index == _set.Index)) return;
        _set = set;

        foreach (var loop in _loops) loop.FadingOut = true;
        _callers.Clear();
        if (set is null) return;

        foreach (var sound in set.Sounds)
        {
            if (sound.IsContinuous)
            {
                // A loop keeps one wave from the table for as long as the set plays.
                if (_audio.Resolve(set.SoundTableId, sound.Type) is not { } r || _audio.GetLoopingStream(r.Wave.Id) is not { } stream) continue;
                var player = new AudioStreamPlayer { Stream = stream, VolumeDb = -80f, Bus = GameSettings.Buses.Ambient };
                AddChild(player);
                player.Play();
                _loops.Add(new Loop(player, sound.Volume * r.Volume));
            }
            else
            {
                _callers.Add(new Caller(set.SoundTableId, sound) { Wait = NextWait(sound) });
            }
        }
    }

    public override void _Process(double delta)
    {
        float step = (float)delta / FadeSeconds;
        for (int i = _loops.Count - 1; i >= 0; i--)
        {
            var loop = _loops[i];
            loop.Level = Math.Clamp(loop.Level + (loop.FadingOut ? -step : step), 0f, 1f);
            loop.Player.VolumeDb = _audio.ToDb(loop.Volume * loop.Level * _audio.AmbientVolume);
            if (loop.FadingOut && loop.Level <= 0)
            {
                loop.Player.QueueFree();
                _loops.RemoveAt(i);
            }
        }

        foreach (var caller in _callers)
        {
            caller.Wait -= delta;
            if (caller.Wait > 0) continue;
            caller.Wait = NextWait(caller.Sound);
            if (_audio.Rng.NextDouble() >= caller.Sound.BaseChance) continue;
            if (_audio.Resolve(caller.Table, caller.Sound.Type) is not { } r || _audio.GetStream(r.Wave.Id) is not { } stream) continue;
            var player = Array.Find(_oneShots, p => !p.Playing) ?? _oneShots[0];
            player.Stream = stream;
            player.VolumeDb = _audio.ToDb(caller.Sound.Volume * r.Volume * _audio.AmbientVolume);
            player.Play();
        }
    }

    private double NextWait(AmbientSound s)
    {
        double min = Math.Max(0.5, s.MinRate), max = Math.Max(min, s.MaxRate);
        return min + _audio.Rng.NextDouble() * (max - min);
    }

    private sealed class Loop(AudioStreamPlayer player, float volume)
    {
        public AudioStreamPlayer Player { get; } = player;
        public float Volume { get; } = volume;
        public float Level;
        public bool FadingOut;
    }

    private sealed class Caller(uint table, AmbientSound sound)
    {
        public uint Table { get; } = table;
        public AmbientSound Sound { get; } = sound;
        public double Wait;
    }
}
