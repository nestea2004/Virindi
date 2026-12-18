using System.Numerics;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Players;

/// <summary>The player tracker's settings.</summary>
public sealed class PlayerTrackerSettings
{
    public bool Enabled { get; set; } = true;
}

/// <summary>A player seen: when and where last.</summary>
public sealed class TrackedPlayer
{
    public string Name { get; set; } = "";
    public uint Guid { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public uint Cell { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    public Position Position => new(Cell, new Vector3(X, Y, Z), Quaternion.Identity);
    public string Coords => NavGeometry.Coords(Position);
    public string Landblock => (Cell >> 16).ToString("X4");
}

/// <summary>
/// Remembers every other player seen (after Mag-Tools' player tracker by Mag-nus): name, when
/// first and last seen, and where. Kept per server in the data folder, shared by all your
/// characters there.
/// </summary>
public sealed class PlayerTrackerModule : MagToolsFeature<PlayerTrackerSettings>
{
    public const string Area = "players";

    public override string Name => "PlayerTracker";
    public override bool Enabled => Settings.Enabled;

    private Dictionary<string, TrackedPlayer> _players = new(StringComparer.OrdinalIgnoreCase);
    private BotContext? _ctx;
    private string? _openKey, _file;
    private bool _dirty;
    private DateTime _nextSave;

    /// <summary>The players seen, most recently seen first.</summary>
    public IReadOnlyList<TrackedPlayer> Players => _players.Values.OrderByDescending(p => p.LastSeen).ToList();

    public TrackedPlayer? Find(string name) => _players.GetValueOrDefault(name);

    public event Action? Changed;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.ObjectAdded += Saw;
        ctx.Host.MagToolsObjectMoved += Saw;
    }

    /// <summary>Adds a player by hand (an import, the page's sample data).</summary>
    public void Add(TrackedPlayer player)
    {
        _players[player.Name] = player;
        Touch();
    }

    public void Clear()
    {
        _players.Clear();
        Touch();
    }

    private void Saw(WorldObject o)
    {
        if (!Settings.Enabled || _ctx is not { } ctx || !o.IsPlayer || o.Guid == ctx.Host.PlayerGuid || o.Name.Length == 0) return;
        if (o.Position is not { } p || !o.IsInWorld) return;
        Open();
        if (!_players.TryGetValue(o.Name, out var t)) _players[o.Name] = t = new TrackedPlayer { Name = o.Name, FirstSeen = ctx.Now };
        bool moved = t.Cell != p.Cell || Vector3.Distance(new Vector3(t.X, t.Y, t.Z), p.Local) > 5;
        t.Guid = o.Guid;
        t.LastSeen = ctx.Now;
        (t.Cell, t.X, t.Y, t.Z) = (p.Cell, p.Local.X, p.Local.Y, p.Local.Z);
        if (moved) Touch(); else _dirty = true;
    }

    public override void Background(BotContext ctx)
    {
        _ctx = ctx;
        if (ctx.Host.PlayerGuid is null) return;
        Open();
        if (_dirty && ctx.Now >= _nextSave) Save();
    }

    public override void SaveSettings(BotProfile profile)
    {
        base.SaveSettings(profile);
        if (_dirty) Save();
    }

    private void Open()
    {
        if (_ctx is not { } ctx) return;
        string key = ctx.Host.MagToolsServer + "|" + ctx.Host.MagToolsDataFolder;
        if (key == _openKey) return;
        if (_dirty) Save();
        _openKey = key;
        _file = MagToolsStore.PathOf(ctx.Host, Area, MagToolsStore.SafeName(ctx.Host.MagToolsServer) + ".json");
        var seen = _players;
        _players = new(StringComparer.OrdinalIgnoreCase);
        foreach (var p in MagToolsStore.Load<List<TrackedPlayer>>(_file) ?? new()) _players[p.Name] = p;
        // Seen before the server's name arrived: still this server.
        foreach (var p in seen.Values)
            if (!_players.TryGetValue(p.Name, out var old) || old.LastSeen < p.LastSeen) { _players[p.Name] = p; _dirty = true; }
        Changed?.Invoke();
    }

    private void Touch()
    {
        _dirty = true;
        Changed?.Invoke();
    }

    private void Save()
    {
        if (_file is not null) MagToolsStore.Save(_file, _players.Values.ToList());
        _dirty = false;
        if (_ctx is { } ctx) _nextSave = ctx.Now + TimeSpan.FromSeconds(10);
    }
}
