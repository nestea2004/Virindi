using System.Numerics;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.MagTools.Corpses;

/// <summary>The corpse tracker's settings.</summary>
public sealed class CorpseTrackerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Track every corpse seen, not only your own and the ones you killed.</summary>
    public bool TrackAllCorpses { get; set; }
    /// <summary>Track the corpses of what you killed (an identified corpse says "Killed by you").</summary>
    public bool TrackMyKills { get; set; } = true;
}

/// <summary>A corpse being tracked: where it lies, when it was seen, and whether it was opened.</summary>
public sealed class TrackedCorpse
{
    public uint Guid { get; set; }
    public string Name { get; set; } = "";
    public DateTime Seen { get; set; }
    public uint Cell { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    /// <summary>Your own corpse (kept a week); other corpses are kept two hours.</summary>
    public bool Mine { get; set; }
    public bool Opened { get; set; }

    public Position Position => new(Cell, new Vector3(X, Y, Z), Quaternion.Identity);
    /// <summary>"42.1N, 33.6E" (with "(in)" inside buildings and dungeons): where to go.</summary>
    public string Coords => NavGeometry.Coords(Position);
    public string Landblock => (Cell >> 16).ToString("X4");
}

/// <summary>
/// Remembers corpses (after Mag-Tools' corpse tracker by Mag-nus): your own, the ones you killed
/// and, optionally, every corpse seen, with where and when, so a death can be found again later.
/// Kept per character and server in the data folder: your corpses for a week, others for two
/// hours. A corpse leaves the list when it vanishes close by (looted or decayed) or ages out.
/// </summary>
public sealed class CorpseTrackerModule : MagToolsFeature<CorpseTrackerSettings>
{
    public static readonly TimeSpan KeepMine = TimeSpan.FromDays(7), KeepOthers = TimeSpan.FromHours(2);
    /// <summary>A corpse that disappears within this many metres was looted or decayed, not merely out of sight.</summary>
    public const float GoneWithin = 10f;
    public const string Area = "corpses";

    public override string Name => "CorpseTracker";
    public override bool Enabled => Settings.Enabled;

    private List<TrackedCorpse> _corpses = new();
    private BotContext? _ctx;
    private string? _file, _openKey;
    private bool _dirty;
    private DateTime _nextSave, _nextPrune;

    /// <summary>The corpses tracked, newest first.</summary>
    public IReadOnlyList<TrackedCorpse> Corpses => _corpses.OrderByDescending(c => c.Seen).ToList();

    public event Action? Changed;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.ObjectAdded += Seen;
        ctx.Host.ObjectRemoved += Gone;
        ctx.Host.LootAppraised += Appraised;
    }

    public void Clear()
    {
        _corpses.Clear();
        Touch();
    }

    /// <summary>Adds a corpse by hand (an import, the page's sample data).</summary>
    public void Add(TrackedCorpse corpse)
    {
        _corpses.RemoveAll(c => c.Guid == corpse.Guid);
        _corpses.Add(corpse);
        Touch();
    }

    public void Forget(uint guid)
    {
        if (_corpses.RemoveAll(c => c.Guid == guid) > 0) Touch();
    }

    public static bool IsCorpse(WorldObject o) =>
        (o.DescriptionFlags & ObjectDescriptionFlags.Corpse) != 0 || o.Name.StartsWith("Corpse of ", StringComparison.Ordinal);

    private string MyName => _ctx?.Host.Player?.Name ?? "";

    private void Seen(WorldObject o)
    {
        if (!Settings.Enabled || _ctx is null || !IsCorpse(o) || o.Position is not { } p) return;
        Open();
        bool mine = MyName.Length > 0 && o.Name == "Corpse of " + MyName;
        var known = _corpses.FirstOrDefault(c => c.Guid == o.Guid);
        if (known is not null)
        {
            // The same id somewhere else is a new corpse.
            if ((known.Cell >> 16) == (p.Cell >> 16) && Vector3.Distance(known.Position.Local, p.Local) <= 1) return;
            _corpses.Remove(known);
        }
        if (!mine && !Settings.TrackAllCorpses) return;
        Track(o, p, mine);
    }

    private void Track(WorldObject o, Position p, bool mine)
    {
        _corpses.Add(new TrackedCorpse
        {
            Guid = o.Guid, Name = o.Name, Seen = _ctx!.Now, Cell = p.Cell, X = p.Local.X, Y = p.Local.Y, Z = p.Local.Z, Mine = mine,
        });
        if (mine) _ctx.Host.Notify($"Corpse tracked: {o.Name} at {NavGeometry.Coords(p)}");
        Touch();
    }

    /// <summary>An identified corpse that says you killed it.</summary>
    private void Appraised(ItemAppraisal a)
    {
        if (!Settings.Enabled || !Settings.TrackMyKills || _ctx is null || MyName.Length == 0) return;
        if (_ctx.Host.Find(a.Guid) is not { } o || !IsCorpse(o) || o.Position is not { } p || _corpses.Any(c => c.Guid == o.Guid)) return;
        string text = (a.String(Prop.Str.LongDesc) ?? "") + " " + (a.String(Prop.Str.ShortDesc) ?? "");
        if (text.Contains("Killed by " + MyName, StringComparison.OrdinalIgnoreCase)) Track(o, p, mine: false);
    }

    private void Gone(uint guid)
    {
        if (_ctx is null || _corpses.FirstOrDefault(c => c.Guid == guid) is not { } corpse) return;
        if (_ctx.Host.Player?.Position is not { } me) return;
        if (Vector3.Distance(me.Global, corpse.Position.Global) <= GoneWithin)
        {
            _corpses.Remove(corpse);
            Touch();
        }
    }

    public override void Background(BotContext ctx)
    {
        _ctx = ctx;
        if (ctx.Host.PlayerGuid is null) return;
        Open();
        foreach (var c in _corpses)
            if (!c.Opened && ctx.Host.LootIsOpen(c.Guid)) { c.Opened = true; Touch(); }
        if (ctx.Now >= _nextPrune)
        {
            _nextPrune = ctx.Now + TimeSpan.FromMinutes(1);
            if (_corpses.RemoveAll(c => ctx.Now - c.Seen > (c.Mine ? KeepMine : KeepOthers)) > 0) Touch();
        }
        if (_dirty && ctx.Now >= _nextSave) Save();
    }

    public override void SaveSettings(BotProfile profile)
    {
        base.SaveSettings(profile);
        if (_dirty) Save();
    }

    /// <summary>Loads this character's list the first time it is needed (and again for another character).</summary>
    private void Open()
    {
        if (_ctx is not { } ctx || MyName.Length == 0) return;
        string key = MyName + "|" + ctx.Host.MagToolsServer + "|" + ctx.Host.MagToolsDataFolder;
        if (key == _openKey) return;
        if (_dirty) Save();
        bool sameCharacter = _openKey?.StartsWith(MyName + "|", StringComparison.Ordinal) == true;
        _openKey = key;
        _file = MagToolsStore.PathOf(ctx.Host, Path.Combine(Area, MagToolsStore.SafeName(ctx.Host.MagToolsServer)), MagToolsStore.SafeName(MyName) + ".json");
        var loaded = MagToolsStore.Load<List<TrackedCorpse>>(_file);
        // The server name can arrive after the first corpse: keep what this character already saw.
        _corpses = loaded is null ? (sameCharacter ? _corpses : new()) : loaded.Concat(sameCharacter ? _corpses.Where(c => loaded.All(l => l.Guid != c.Guid)) : []).ToList();
        if (sameCharacter && _corpses.Count > 0) _dirty = true;
        Changed?.Invoke();
    }

    private void Touch()
    {
        _dirty = true;
        if (_ctx is { } ctx && _nextSave < ctx.Now) _nextSave = ctx.Now + TimeSpan.FromSeconds(5);
        Changed?.Invoke();
    }

    private void Save()
    {
        if (_file is not null) MagToolsStore.Save(_file, _corpses);
        _dirty = false;
    }
}
