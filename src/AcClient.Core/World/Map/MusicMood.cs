namespace AcClient.Core.World.Map;

/// <summary>Where music is chosen for; each has a folder of that name.</summary>
public enum MusicPlace { Login, Town, Wilderness, Dungeon, Combat }

/// <summary>
/// Which place's music should play. Walking somewhere counts once the player has stayed a few
/// seconds, so the edge of a town or a cave mouth doesn't flip the music back and forth; a fight
/// counts at once and until it has been quiet for a while.
/// </summary>
public sealed class MusicMood
{
    /// <summary>Seconds somewhere before its music starts, and without a blow before a fight is over.</summary>
    public const double Settle = 4, Quiet = 12;

    private MusicPlace _settled = MusicPlace.Login, _heading = MusicPlace.Login;
    private double _since, _fought = double.NegativeInfinity;

    /// <summary>Where the player is; entering or leaving the world counts at once.</summary>
    public void At(MusicPlace place, double now)
    {
        if (place != _heading) (_heading, _since) = (place, now);
        if (place == MusicPlace.Login) _fought = double.NegativeInfinity;
        if (now - _since >= Settle || place == MusicPlace.Login || _settled == MusicPlace.Login) _settled = place;
    }

    /// <summary>The player hit or was hit.</summary>
    public void Fought(double now) => _fought = now;

    /// <summary>The place without the fight, for when there is no combat music.</summary>
    public MusicPlace Place => _settled;

    public bool Fighting(double now) => _settled != MusicPlace.Login && now - _fought < Quiet;
}

/// <summary>Plays every track of a folder once, in a random order, before any comes round again.</summary>
public sealed class MusicDeck(Random random)
{
    private readonly List<string> _left = new();
    private string? _last;

    /// <summary>The next of <paramref name="tracks"/> (the folder as it is now); null when there are none.</summary>
    public string? Next(IReadOnlyCollection<string> tracks)
    {
        if (tracks.Count == 0) return null;
        _left.RemoveAll(t => !tracks.Contains(t));
        if (_left.Count == 0) _left.AddRange(tracks);
        // Not the same one twice running, where there is a choice.
        var choice = _left.Where(t => t != _last).ToList();
        if (choice.Count == 0) choice = tracks.Where(t => t != _last).DefaultIfEmpty(_left[0]).ToList();
        _last = choice[random.Next(choice.Count)];
        _left.Remove(_last);
        return _last;
    }
}
