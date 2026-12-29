using System.Text.RegularExpressions;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.Loot;

/// <summary>
/// Looting (LifeTank's clsLoot): after kills, opens the corpses the player may loot, appraises
/// what is inside when the filters need it, and moves the wanted items to the pack, a corpse at a
/// time; also picks wanted items off the ground. Stops when the packs are full.
/// </summary>
public sealed class LootModule : BotModule<LootSettings>, Options.IMacroCommandHandler
{
    public override string Name => "Loot";
    public override MacroState State => MacroState.Loot;
    public override int Priority => 50;
    public override bool Enabled => Settings.EnableLooting || (Settings.LootRares && _corpses.Values.Any(c => c.HasRare && !c.Looted));

    // LifeTank's timings (seconds).
    private const double SearchCorpseTime = 3, OpenCorpseTime = 9, SearchItemTime = 9, PickupTime = 10;
    private const double PickupRetry = 2.5, AppraiseSpacing = 0.15, AppraiseTimeout = 4;
    private const double CheckInterval = 1, MaxZDiff = 8;
    /// <summary>How long a corpse stays worth trying (ACE corpses of monsters last a few minutes).</summary>
    public static readonly TimeSpan CorpseLife = TimeSpan.FromMinutes(5);

    private enum Step { Search, OpenCorpse, SearchItems, Pickup, Stop }

    private sealed class CorpseInfo(uint guid, DateTime seen)
    {
        public uint Guid = guid;
        public DateTime Expires = seen + CorpseLife;
        public DateTime IgnoreUntil;
        public DateTime AppraiseSent;
        public bool Appraised;
        public string? Killer;
        public bool HasRare;
        public bool Looted;
        public int Attempts;
        public DateTime? OpenedAt;
        public int Appraisals;
    }

    private readonly Dictionary<uint, CorpseInfo> _corpses = new();
    private readonly Dictionary<uint, (DateTime Sent, int Tries)> _appraising = new();
    private readonly Dictionary<uint, string?> _decided = new();
    private readonly List<(uint Guid, string Reason)> _toLoot = new();
    private readonly HashSet<uint> _skipped = new();
    private readonly List<string> _recent = new();
    private readonly HashSet<uint> _profileSalvage = new();

    private VTankLootProfile? _profile;
    private VTankLootEvaluator? _evaluator;
    private string _profilePath = "";
    private DateTime _profileStamp;

    private BotContext _ctx = null!;
    private Step _step = Step.Search;
    private CorpseInfo? _corpse;
    private uint _item;
    private string _itemReason = "";
    private bool _ground;
    private int _tries;
    private DateTime _secureUntil, _nextTry, _nextAppraise, _nextCheck;

    /// <summary>An item was looted (moved from a corpse or the ground into the pack).</summary>
    public event Action<LootItem>? ItemLooted;

    public int CorpsesLooted { get; private set; }
    public int ItemsLooted { get; private set; }
    /// <summary>Items picked up since the last complete salvage (LifeTank's NumItemsPickedUp).</summary>
    public int ItemsSinceSalvage { get; set; }
    /// <summary>The last items looted, newest last.</summary>
    public IReadOnlyList<string> Recent => _recent;
    /// <summary>Corpses being tracked (seen, not yet looted, not expired).</summary>
    public int CorpsesKnown => _corpses.Values.Count(c => !c.Looted);

    public string StepText => _step switch
    {
        Step.Search => "Searching corpse",
        Step.OpenCorpse => "Opening corpse",
        Step.SearchItems => "Searching items on corpse",
        Step.Pickup => "Picking up item",
        _ => "Stopping looting",
    };

    public static bool IsCorpse(WorldObject o) =>
        (o.DescriptionFlags & ObjectDescriptionFlags.Corpse) != 0 || o.Name.StartsWith("Corpse of ", StringComparison.Ordinal);

    // ------------------------------------------------------------------ events

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.ObjectAdded += OnObjectAdded;
        ctx.Host.ObjectRemoved += OnObjectRemoved;
        ctx.Host.LootAppraised += OnAppraised;
        ctx.Host.UseDone += OnUseDone;
    }

    private void OnObjectAdded(WorldObject o)
    {
        if (!IsCorpse(o) || !o.IsInWorld || _corpses.ContainsKey(o.Guid)) return;
        _corpses[o.Guid] = new CorpseInfo(o.Guid, _ctx.Now)
        {
            Expires = _ctx.Now.AddMinutes(Math.Clamp(Settings.CorpseCacheTimeoutMinutes, 1, 1440))
        };
    }

    private void OnObjectRemoved(uint guid)
    {
        _corpses.Remove(guid);
        _decided.Remove(guid);
    }

    private static readonly Regex KilledBy = new(@"Killed by (.+?)\.(\s|$)", RegexOptions.Compiled);

    private void OnAppraised(ItemAppraisal a)
    {
        _appraising.Remove(a.Guid);
        if (!_corpses.TryGetValue(a.Guid, out var corpse)) return;
        corpse.Appraised = true;
        string desc = a.String(Prop.Str.LongDesc) ?? "";
        var m = KilledBy.Match(desc);
        corpse.Killer = m.Success ? m.Groups[1].Value : null;
        if (desc.Contains("rare", StringComparison.OrdinalIgnoreCase) && IsMine(corpse))
        {
            corpse.HasRare = true;
            _ctx.Log(this, $"A rare is on the {_ctx.Host.Find(a.Guid)?.Name ?? "corpse"}!", BotLogLevel.Action);
        }
    }

    private void OnUseDone(uint error)
    {
        // LifeTank's HandleActionFailure: can't reach, in use, can't be used, can't open.
        if (error == 0 || _step != Step.OpenCorpse || _corpse is null || _ctx.Engine.Current != this) return;
        _ctx.Log(this, $"Can't open {Describe(_corpse.Guid)} ({AcClient.Core.World.Interaction.WeenieErrors.Describe(error)}): ignoring it for a while.", BotLogLevel.Warning);
        Ignore(_corpse);
        _corpse = null;
        _step = Step.Stop;
    }

    // ------------------------------------------------------------------ engine

    public override void Background(BotContext ctx)
    {
        // Corpses are appraised as they come near: who killed it, and whether it holds a rare.
        if (ctx.Now >= _nextAppraise)
            foreach (var c in _corpses.Values)
            {
                if (c.Appraised || c.Looted || c.Appraisals >= 2) continue;
                if (c.AppraiseSent != default && ctx.Now - c.AppraiseSent < TimeSpan.FromSeconds(AppraiseTimeout)) continue;
                if (!InRange(ctx, c.Guid, Settings.PickupRange * 2)) continue;
                ctx.Host.Appraise(c.Guid);
                c.AppraiseSent = ctx.Now;
                c.Appraisals++;
                _nextAppraise = ctx.Now + TimeSpan.FromSeconds(AppraiseSpacing);
                break;
            }
        foreach (var dead in _corpses.Values.Where(c => ctx.Now > c.Expires).Select(c => c.Guid).ToList()) _corpses.Remove(dead);
    }

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Now < _nextCheck) return false;
        _nextCheck = ctx.Now + TimeSpan.FromSeconds(CheckInterval);
        if (ctx.Host.Player?.Position is null) return false;
        bool rare = Settings.LootRares && _corpses.Values.Any(c => c.HasRare && CanLoot(ctx, c));
        if (!Settings.EnableLooting && !rare) return false;
        if (ctx.Host.LootFreeSlots < Settings.MinFreeSlots) return false;
        if (!rare && !Settings.BoostLootPriority && CombatIsBusy(ctx)) return false;
        return FindCorpse(ctx) is not null || (Settings.LootGround && Settings.EnableLooting && FindGroundItem(ctx) is not null);
    }

    /// <summary>Without "boost loot priority" LifeTank looted only when combat had no target: don't take over from (or ahead of) a fight.</summary>
    private bool CombatIsBusy(BotContext ctx)
    {
        if (ctx.Engine.Current is { State: MacroState.Combat }) return true;
        foreach (var m in ctx.Engine.Modules)
        {
            if (m == this || m.State != MacroState.Combat || !m.Enabled) continue;
            try { if (m.WantsControl(ctx)) return true; }
            catch { }
        }
        return false;
    }

    public override void Begin(BotContext ctx)
    {
        ResetCorpse();
        SetStep(ctx, Step.Search);
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        if (_corpse is { Looted: false } c && !interrupted && _step == Step.OpenCorpse && c.IgnoreUntil <= ctx.Now) Ignore(c);
        ResetCorpse();
        _step = Step.Search;
    }

    private void ResetCorpse()
    {
        _corpse = null;
        _item = 0;
        _ground = false;
        _toLoot.Clear();
        _appraising.Clear();
        _skipped.Clear();
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_step == Step.Stop) return BotStatus.Done;
        if (ctx.Now > _secureUntil)
        {
            ctx.Log(this, $"{StepText}: took too long, stopping.", BotLogLevel.Warning);
            if (_corpse is not null && _step == Step.OpenCorpse) Ignore(_corpse);
            return BotStatus.Done;
        }
        switch (_step)
        {
            case Step.Search: return Search(ctx);
            case Step.OpenCorpse: return OpenCorpse(ctx);
            case Step.SearchItems: return SearchItems(ctx);
            case Step.Pickup: return Pickup(ctx);
            default: return BotStatus.Done;
        }
    }

    private void SetStep(BotContext ctx, Step step)
    {
        _step = step;
        double secure = step switch
        {
            Step.Search => SearchCorpseTime,
            Step.OpenCorpse => Math.Max(OpenCorpseTime, Settings.CorpseOpenTimeoutSeconds + 1),
            Step.SearchItems => Math.Max(SearchItemTime, Settings.CorpseItemAppearanceTimeoutSeconds + 1)
                + 2 * _appraising.Count,
            Step.Pickup => PickupTime,
            _ => 8,
        };
        _secureUntil = ctx.Now + TimeSpan.FromSeconds(secure);
        _tries = 0;
        _nextTry = ctx.Now;
    }

    // ------------------------------------------------------------------ steps

    private BotStatus Search(BotContext ctx)
    {
        if (Settings.LootGround && Settings.EnableLooting && FindGroundItem(ctx) is { } ground)
        {
            _ground = true;
            BeginPickup(ctx, ground.Guid, _decided.GetValueOrDefault(ground.Guid) ?? "wanted");
            return BotStatus.Running;
        }
        if (FindCorpse(ctx) is not { } corpse) return BotStatus.Done;
        _corpse = corpse;
        _decided.Clear();
        SetStep(ctx, Step.OpenCorpse);
        return BotStatus.Running;
    }

    private BotStatus OpenCorpse(BotContext ctx)
    {
        var corpse = _corpse!;
        if (ctx.Host.LootIsOpen(corpse.Guid))
        {
            ctx.Release();
            SetStep(ctx, Step.SearchItems);
            corpse.OpenedAt = ctx.Now;
            return SearchItems(ctx);
        }
        if (ctx.Host.Find(corpse.Guid) is null || !CanLoot(ctx, corpse)) { SetStep(ctx, Step.Search); return BotStatus.Running; }
        if (ctx.Now < _nextTry || ctx.Busy) return BotStatus.Running;
        if (corpse.Attempts >= Settings.BlacklistCorpseOpenAttemptCount)
        {
            Ignore(corpse);
            SetStep(ctx, Step.Search);
            return BotStatus.Running;
        }
        if (_tries == 0) ctx.Log(this, $"Opening {Describe(corpse.Guid)}");
        // Using a corpse walks the character to it (the server moves us) and opens it.
        ctx.Host.Use(corpse.Guid);
        corpse.Attempts++;
        _tries++;
        var wait = TimeSpan.FromSeconds(Math.Clamp(Settings.CorpseOpenTimeoutSeconds, 1, 60));
        ctx.Wait(wait);
        _nextTry = ctx.Now + wait;
        return BotStatus.Running;
    }

    private BotStatus SearchItems(BotContext ctx)
    {
        var corpse = _corpse!;
        if (ctx.Host.Find(corpse.Guid) is null || !InRange(ctx, corpse.Guid, Settings.PickupRange + 5))
        {
            SetStep(ctx, Step.Search);
            return BotStatus.Running;
        }
        if (ctx.Host.LootFreeSlots < Settings.MinFreeSlots)
        {
            ctx.Log(this, "Backpack is full - can't pick up any more items.", BotLogLevel.Warning);
            ctx.Host.Notify("LifeTank: your packs are full, looting stopped.");
            return BotStatus.Done;
        }

        bool mustAppraise = Settings.MustAppraise || corpse.HasRare;
        bool progress = false;
        foreach (var obj in ctx.Host.LootItemsIn(corpse.Guid))
        {
            if (_decided.ContainsKey(obj.Guid) || _skipped.Contains(obj.Guid) || _toLoot.Any(t => t.Guid == obj.Guid)) continue;
            var appraisal = ctx.Host.LootAppraisal(obj.Guid);
            if (appraisal is null && WantsAppraisal(ctx, obj, mustAppraise))
            {
                if (_appraising.TryGetValue(obj.Guid, out var pending))
                {
                    if (ctx.Now - pending.Sent < TimeSpan.FromSeconds(Settings.CorpseItemIDTimeoutSeconds)) continue;
                    if (pending.Tries >= 2) { Decide(ctx, obj, null); progress = true; continue; }
                }
                if (ctx.Now < _nextAppraise) continue;
                ctx.Host.Appraise(obj.Guid);
                _appraising[obj.Guid] = (ctx.Now, (pending.Tries) + 1);
                _nextAppraise = ctx.Now + TimeSpan.FromSeconds(AppraiseSpacing);
                _secureUntil = Max(_secureUntil, ctx.Now.AddSeconds(Math.Max(SearchItemTime, Settings.CorpseItemIDTimeoutSeconds + 1)));
                continue;
            }
            Decide(ctx, obj, appraisal);
            progress = true;
        }
        if (progress) _secureUntil = Max(_secureUntil, ctx.Now + TimeSpan.FromSeconds(SearchItemTime));

        if (_toLoot.Count > 0)
        {
            if (ctx.Busy) return BotStatus.Running;
            var (guid, reason) = _toLoot[0];
            _toLoot.RemoveAt(0);
            BeginPickup(ctx, guid, reason);
            return BotStatus.Running;
        }
        if (_appraising.Count > 0) return BotStatus.Running;
        if (corpse.OpenedAt is { } opened && (ctx.Now - opened).TotalSeconds < Settings.CorpseItemAppearanceTimeoutSeconds)
            return BotStatus.Running;

        // Nothing more to loot: this corpse is done.
        corpse.Looted = true;
        CorpsesLooted++;
        if (Settings.CloseCorpses) ctx.Host.LootClose(corpse.Guid);
        _step = Step.Stop;
        return BotStatus.Done;
    }

    private void Decide(BotContext ctx, WorldObject obj, ItemAppraisal? appraisal)
    {
        _appraising.Remove(obj.Guid);
        var item = new LootItem(obj, appraisal, ctx.Host.LootSpellName);
        string? reason = WhyPickUp(ctx, item);
        _decided[obj.Guid] = reason;
        if (reason is not null) _toLoot.Add((obj.Guid, reason));
    }

    /// <summary>Why to pick an item up (null: leave it): the VTank profile when one is in use, else the filters.</summary>
    private string? WhyPickUp(BotContext ctx, LootItem item)
    {
        if (ctx.TryModule<Buffs.ManaModule>()?.WantsStone(ctx.Host, item.Object) == true)
            return "mana stone";
        if (Evaluator(ctx) is not { } vt)
            return LootRules.WhyPickUp(item, Settings, name => CarriedCount(ctx, name), ctx.Host.Spellbook.Knows);
        if (!LootRules.CanPickUp(item.Object)) return null;
        if (item.IsRare) return "rare";
        var decision = vt.Decide(item, final: true);
        if (!decision.Loot) return null;
        if (decision.Action == VTankLootAction.Salvage) _profileSalvage.Add(item.Guid);
        else _profileSalvage.Remove(item.Guid);
        return "VTank " + decision.Reason;
    }

    /// <summary>Whether to appraise an item before deciding: the profile has a rule that needs it, or (no profile) the filters do.</summary>
    private bool WantsAppraisal(BotContext ctx, WorldObject obj, bool mustAppraise)
    {
        if (Evaluator(ctx) is { } vt)
            return LootRules.CanPickUp(obj) && vt.Decide(new LootItem(obj, null, ctx.Host.LootSpellName)).NeedsAppraisal;
        return mustAppraise && LootRules.WorthAppraising(obj);
    }

    // ------------------------------------------------------------------ VTank profile

    /// <summary>Why the profile isn't in use, when <see cref="LootSettings.UseVTankProfile"/> is on but it couldn't be read.</summary>
    public string? ProfileError { get; private set; }

    /// <summary>The VTank profile in use: <see cref="LootSettings.VTankProfilePath"/>, read again when the file changes. Null when off or unreadable.</summary>
    public VTankLootProfile? Profile
    {
        get
        {
            if (!Settings.UseVTankProfile || string.IsNullOrWhiteSpace(Settings.VTankProfilePath)) return null;
            string path = Settings.VTankProfilePath;
            DateTime stamp;
            try { stamp = File.GetLastWriteTimeUtc(path); }
            catch { stamp = default; }
            if (_profile is not null && path == _profilePath && stamp == _profileStamp) return _profile;
            if (path == _profilePath && stamp == _profileStamp && ProfileError is not null) return null;
            LoadProfile(path);
            return _profile;
        }
    }

    /// <summary>Reads a profile (the Loot page's Load button); the error is in <see cref="ProfileError"/> when it can't be.</summary>
    public VTankLootProfile? LoadProfile(string path)
    {
        _profilePath = path;
        try { _profileStamp = File.GetLastWriteTimeUtc(path); }
        catch { _profileStamp = default; }
        try
        {
            _profile = VTankLootProfile.Load(path);
            _evaluator = new VTankLootEvaluator(_profile);
            ProfileError = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        {
            _profile = null;
            _evaluator = null;
            ProfileError = e.Message;
        }
        _decided.Clear();
        return _profile;
    }

    /// <summary>Whether the profile wanted this looted item salvaged (the salvager takes it).</summary>
    public bool ProfileSalvages(uint guid) => _profileSalvage.Contains(guid);

    private VTankLootEvaluator? Evaluator(BotContext ctx)
    {
        if (Profile is null || _evaluator is not { } vt) return null;
        vt.Character = ctx.Host.VTankLootCharacter;
        vt.CarriedMatching = rule => ctx.Host.LootCarried()
            .Where(o => vt.Match(rule, new LootItem(o, ctx.Host.LootAppraisal(o.Guid), ctx.Host.LootSpellName)) == VTankMatch.Yes)
            .Sum(o => Math.Max(1, o.Details.StackSize ?? 1));
        return vt;
    }

    private void BeginPickup(BotContext ctx, uint item, string reason)
    {
        _item = item;
        _itemReason = reason;
        SetStep(ctx, Step.Pickup);
        var obj = ctx.Host.Find(item);
        var view = obj is null ? null : new LootItem(obj, ctx.Host.LootAppraisal(item), ctx.Host.LootSpellName);
        string text = $"Looting {(view?.Name ?? Describe(item))}";
        if (view is { Workmanship: > 0 }) text += $" [Work: {view.Workmanship}]";
        if (view is not null && Settings.PickupValuable) text += $" [Value: {view.Value}]";
        if (view is { Burden: > 0 } && Settings.BurdenRatio) text += $" [Burden: {view.Burden} - Ratio: {view.Value / view.Burden}]";
        ctx.Log(this, text + $" ({reason})", BotLogLevel.Action);
    }

    private BotStatus Pickup(BotContext ctx)
    {
        uint me = ctx.Host.PlayerGuid ?? 0;
        var obj = ctx.Host.Find(_item);
        bool carried = ctx.Host.LootIsCarried(_item);
        bool left = _tries > 0 && !carried && (obj is null || (_ground ? !obj.IsInWorld : !ctx.Host.LootItemsIn(_corpse!.Guid).Any(o => o.Guid == _item)));
        if (carried || left)
        {
            // Picked up (a stackable item may have merged into a stack we carry, so it is gone rather than carried).
            ctx.Release();
            OnPickedUp(ctx, obj);
            if (_ground) { _step = Step.Stop; return BotStatus.Done; }
            SetStep(ctx, Step.SearchItems);
            return BotStatus.Running;
        }
        if (obj is null) { GiveUpItem(ctx, "it is gone"); return BotStatus.Running; }
        if (ctx.Now < _nextTry) return BotStatus.Running;
        if (_tries >= Settings.CorpseLootItemMaxAttempts) { GiveUpItem(ctx, "it can't be picked up"); return BotStatus.Running; }
        if (ctx.Busy && _tries == 0) return BotStatus.Running;
        ctx.Host.MoveItem(_item, me, 0);
        _tries++;
        ctx.Wait(TimeSpan.FromSeconds(1));
        _nextTry = ctx.Now + TimeSpan.FromSeconds(PickupRetry);
        return BotStatus.Running;
    }

    private void GiveUpItem(BotContext ctx, string why)
    {
        ctx.Log(this, $"Leaving {Describe(_item)}: {why}.", BotLogLevel.Warning);
        _skipped.Add(_item);
        _decided[_item] = null;
        ctx.Release();
        if (_ground) { _step = Step.Stop; return; }
        SetStep(ctx, Step.SearchItems);
    }

    private void OnPickedUp(BotContext ctx, WorldObject? obj)
    {
        ItemsLooted++;
        ItemsSinceSalvage++;
        _decided[_item] = _itemReason;
        string name = obj?.Name ?? Describe(_item);
        _recent.Add(name);
        if (_recent.Count > 20) _recent.RemoveAt(0);
        if (obj is not null) ItemLooted?.Invoke(new LootItem(obj, ctx.Host.LootAppraisal(_item), ctx.Host.LootSpellName));
    }

    // ------------------------------------------------------------------ finding things

    private CorpseInfo? FindCorpse(BotContext ctx) =>
        _corpses.Values.Where(c => CanLoot(ctx, c))
            .OrderByDescending(c => c.HasRare)
            .ThenBy(c => Distance(ctx, c.Guid))
            .FirstOrDefault();

    /// <summary>LifeTank's IsValidCorpse / CanLootCorpse: ours (or a fellow's), on the ground, near, not looted, not ignored, not expired.</summary>
    private bool CanLoot(BotContext ctx, CorpseInfo c)
    {
        if (Settings.LootOnlyRareCorpses && !c.HasRare) return false;
        if (c.Looted || ctx.Now < c.IgnoreUntil || ctx.Now > c.Expires) return false;
        var obj = ctx.Host.Find(c.Guid);
        if (obj is null || !obj.IsInWorld) return false;
        if (!InRange(ctx, c.Guid, Settings.PickupRange)) return false;
        if (_corpse != c && Settings.MinCorpseRange > 0 && Distance(ctx, c.Guid) < Settings.MinCorpseRange) return false;
        if (Settings.FilterCorpses && LootNameEntry.Find(Settings.Corpses, obj.Name) is not { Enabled: true }) return false;
        if (!c.Appraised)
        {
            // Who killed it is in the appraisal: wait for it a little, then just try (the server refuses what isn't ours).
            return c.Appraisals >= 2 && ctx.Now - c.AppraiseSent > TimeSpan.FromSeconds(AppraiseTimeout);
        }
        if (Settings.LootAllCorpses || IsMine(c)) return true;
        // LifeTank's PlayerShareLoot: a fellow's kill, when that fellow shares loot.
        return Settings.LootFellowshipKills && c.Killer is { } killer && ctx.Host.SocialFellowship?.Find(killer) is { ShareLoot: true };
    }

    private bool IsMine(CorpseInfo c) =>
        c.Killer is not null && string.Equals(c.Killer, _ctx.Host.Player?.Name, StringComparison.OrdinalIgnoreCase);

    private WorldObject? FindGroundItem(BotContext ctx)
    {
        WorldObject? best = null;
        float bestDistance = float.MaxValue;
        foreach (var o in ctx.Host.Objects)
        {
            if (!o.IsInWorld || IsCorpse(o) || !LootRules.CanPickUp(o) || _skipped.Contains(o.Guid)) continue;
            if ((o.DescriptionFlags & ObjectDescriptionFlags.Stuck) != 0 || o.IsPlayer) continue;
            if (!InRange(ctx, o.Guid, Settings.PickupRange)) continue;
            if (!_decided.TryGetValue(o.Guid, out var reason))
            {
                var appraisal = ctx.Host.LootAppraisal(o.Guid);
                if (appraisal is null && WantsAppraisal(ctx, o, Settings.MustAppraise))
                {
                    if (!_appraising.ContainsKey(o.Guid) && ctx.Now >= _nextAppraise)
                    {
                        ctx.Host.Appraise(o.Guid);
                        _appraising[o.Guid] = (ctx.Now, 1);
                        _nextAppraise = ctx.Now + TimeSpan.FromSeconds(AppraiseSpacing);
                    }
                    continue;
                }
                reason = WhyPickUp(ctx, new LootItem(o, appraisal, ctx.Host.LootSpellName));
                _decided[o.Guid] = reason;
            }
            if (reason is null) continue;
            float d = Distance(ctx, o.Guid);
            if (d < bestDistance) { best = o; bestDistance = d; }
        }
        return best;
    }

    private static int CarriedCount(BotContext ctx, string name) =>
        ctx.Host.LootCarried().Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).Sum(o => Math.Max(1, o.Details.StackSize ?? 1));

    /// <summary>Where the character is now (the nav's prediction, ahead of the server's echo).</summary>
    private static Position? MyPosition(BotContext ctx) => ctx.Host.NavPosition ?? ctx.Host.Player?.Position;

    private static float Distance(BotContext ctx, uint guid)
    {
        if (MyPosition(ctx) is not { } me || ctx.Host.Find(guid)?.Position is not { } p) return float.MaxValue;
        return System.Numerics.Vector3.Distance(me.Global, p.Global);
    }

    private static bool InRange(BotContext ctx, uint guid, double range)
    {
        if (MyPosition(ctx) is not { } me || ctx.Host.Find(guid)?.Position is not { } p) return false;
        if (Math.Abs(me.Global.Z - p.Global.Z) > MaxZDiff) return false;
        return System.Numerics.Vector3.Distance(me.Global, p.Global) <= range;
    }

    private void Ignore(CorpseInfo c)
    {
        bool blocked = c.Attempts >= Settings.BlacklistCorpseOpenAttemptCount;
        c.IgnoreUntil = _ctx.Now + TimeSpan.FromSeconds(blocked ? Settings.BlacklistCorpseOpenTimeoutSeconds : 15);
        if (blocked) c.Attempts = 0;
    }

    private string Describe(uint guid) => _ctx.Host.Find(guid)?.Name is { Length: > 0 } n ? n : $"0x{guid:X8}";

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    public IEnumerable<string> CommandHelp => new[] { "loot [on|off] : turns looting on or off (no argument: toggles)" };

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        if (!verb.Equals("loot", StringComparison.OrdinalIgnoreCase)) return false;
        string arg = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        Settings.EnableLooting = arg switch { "on" => true, "off" => false, _ => !Settings.EnableLooting };
        reply($"Looting {(Settings.EnableLooting ? "on" : "off")}. Corpses looted: {CorpsesLooted}, items: {ItemsLooted}.");
        return true;
    }

    /// <summary>Forgets every corpse (the player moved far, or wants to start over).</summary>
    public void ForgetCorpses() => _corpses.Clear();
}
