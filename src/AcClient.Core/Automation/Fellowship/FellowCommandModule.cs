using System.Numerics;
using AcClient.Core.Automation.Options;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.FellowCommands;

/// <summary>The fellowship options (LifeTank's Macro tab: chkEnableAutoFellow, txtFellowPassword, chkAutoFellowList).</summary>
public sealed class FellowshipSettings
{
    /// <summary>chkEnableAutoFellow: recruit players who send the password by tell.</summary>
    public bool EnableAutoFellow { get; set; }
    /// <summary>txtFellowPassword: the word players tell to be recruited.</summary>
    public string FellowPassword { get; set; } = "xp";
    /// <summary>chkAutoFellowList: keep a waiting list when the fellowship is full.</summary>
    public bool AutoFellowList { get; set; }
    /// <summary>MAX_RECRUIT_RANGE, in metres.</summary>
    public float MaxRecruitRange { get; set; } = 15;
    /// <summary>Answer fellows' "heal", "stam", "mana" and "buffs" tells (passed to the healing and buff modules).</summary>
    public bool AnswerRequests { get; set; }
}

/// <summary>
/// LifeTank's fellowship commands (clsFellowCmd, clsMacro.RecruitPlayer/GoFellowshipCmd and the
/// tell handling in clsACEvents): players tell the password to be recruited; when the fellowship
/// is full they wait in the <see cref="FellowList"/> and may tell "list" or "remove"; "!list" and
/// "!crash" on the fellowship channel. Fellows may also ask for heals and buffs, which go to the
/// modules that can serve them (<see cref="IFellowRequestHandler"/>).
/// </summary>
public sealed class FellowCommandModule : BotModule<FellowshipSettings>
{
    /// <summary>SECURE_RECRUIT_TIME.</summary>
    public static readonly TimeSpan SecureTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(30);

    private enum Step { Start, Recruit, Done }

    private BotContext? _ctx;
    private Pending? _pending;
    private Step _step;
    private DateTime _next, _giveUp;
    private Fellowship? _lastFellowship;
    private bool _haveFellowship;
    private readonly Dictionary<string, DateTime> _lastRequest = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Pending(string Name, uint Guid);

    public FellowCommandModule()
    {
        List = new FellowList((n, t) => _ctx?.Host.Tell(n, t), t => _ctx?.Host.SocialFellowshipSay(t), t => { if (_ctx is not null) _ctx.Log(this, t); });
    }

    public override string Name => "Fellowship";
    public override MacroState State => MacroState.FellowCommand;
    public override int Priority => 35;
    public override bool Enabled => Settings.EnableAutoFellow;
    public override bool RunsWhenStopped => true;

    /// <summary>The waiting list.</summary>
    public FellowList List { get; }

    /// <summary>Who is waiting to be recruited (null when nobody).</summary>
    public string? PendingRecruit => _pending?.Name;

    /// <summary>True for tells this module answers (so the auto-responder leaves them alone).</summary>
    public bool IsCommand(string text)
    {
        string t = text.Trim();
        if (Settings.EnableAutoFellow && t.Equals(Settings.FellowPassword.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        if (Settings.AutoFellowList && List.Count > 0 && t.ToLowerInvariant() is "list" or "remove") return true;
        return Settings.AnswerRequests && RequestKind(t) is not null;
    }

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.Chat += OnChat;
    }

    // ------------------------------------------------------------------ chat

    private void OnChat(ChatLine line)
    {
        if (_ctx is not { } ctx) return;
        string me = ctx.Host.Player?.Name ?? "";
        bool fromMe = line.Sender != "" && line.Sender.Equals(me, StringComparison.OrdinalIgnoreCase);
        var category = ChatCategories.Of(line);

        if (category == ChatCategory.Fellowship)
        {
            if (List.Count > 0 && line.Text.Contains("!list", StringComparison.OrdinalIgnoreCase)) ctx.Host.SocialFellowshipSay(List.Describe());
            if (!fromMe && List.WaitingForCrash && line.Text.Contains("!crash", StringComparison.OrdinalIgnoreCase)) List.FoundCrash();
            return;
        }

        if (line.Sender == "" && _pending is { } p && line.Text.Contains("already a member of a fellowship", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Host.Tell(p.Name, "You are already in a fellow, drop old fellow!");
            _pending = null;
            return;
        }

        if (line.Type != ChatMessageType.Tell || line.Sender == "" || fromMe) return;
        if (line.SenderGuid is { } g && !(new WorldObject(g).IsPlayer)) return; // NPCs and monsters talk by tell too
        if (!ctx.Engine.Running) return; // LifeTank answered only while the macro ran
        OnTell(ctx, line.Sender, line.SenderGuid ?? 0, line.Text.Trim());
    }

    private void OnTell(BotContext ctx, string sender, uint guid, string text)
    {
        string lower = text.ToLowerInvariant();
        // Waiting-list commands (CheckCommand).
        if (Settings.AutoFellowList && List.Count > 0)
        {
            if (lower == "list") { ctx.Host.Tell(sender, List.Describe()); return; }
            if (lower == "remove") { List.Remove(sender); return; }
        }
        if (Settings.EnableAutoFellow && text.Equals(Settings.FellowPassword.Trim(), StringComparison.OrdinalIgnoreCase) && Settings.FellowPassword.Trim() != "")
        {
            OnPasswordAccepted(ctx, sender, guid);
            return;
        }
        if (Settings.AnswerRequests && RequestKind(text) is { } kind) OnRequest(ctx, sender, guid, kind);
    }

    /// <summary>OnPasswordAccepted: someone told the password.</summary>
    private void OnPasswordAccepted(BotContext ctx, string name, uint guid)
    {
        ctx.Log(this, name + " wants to join the fellowship.");
        var fellowship = ctx.Host.SocialFellowship;
        var player = FindPlayer(ctx, name, guid);
        if (fellowship is null)
            ctx.Host.Tell(name, $"Sorry {name}, but I'm not part of a fellowship right now.");
        else if ((guid != 0 && fellowship.Find(guid) is not null) || fellowship.Find(name) is not null)
            ctx.Host.Tell(name, "Hey, you're already in the fellowship !");
        else if (List.IsOnList(name))
        {
            if (List.IsTurnOf(name)) Recruit(ctx, name, player);
            else ctx.Host.Tell(name, "Sorry, it's not your turn yet");
        }
        else if (List.Count > 0 && Settings.AutoFellowList)
            List.Add(name);
        else if (fellowship.Members.Count >= FellowList.MaxFellows)
        {
            ctx.Host.Tell(name, $"Sorry {name}, but the fellowship is currently full (max : {FellowList.MaxFellows})");
            if (Settings.AutoFellowList) List.Add(name);
        }
        else if (player is not null) Recruit(ctx, name, player);
        else ctx.Host.Tell(name, "You are to far away!");
    }

    /// <summary>clsMacro.RecruitPlayer: queue the recruit until the macro gets to it.</summary>
    private void Recruit(BotContext ctx, string name, WorldObject? player)
    {
        if (player is null) { ctx.Log(this, "Fellowship recruit request, but target was to far away"); return; }
        if (ctx.Host.SocialFellowship is null || _pending is not null) return;
        ctx.Host.Tell(name, "Your fellowship request has been received. Please wait around me until Im ready to recruit you.");
        _pending = new Pending(player.Name != "" ? player.Name : name, player.Guid);
    }

    private static FellowRequestKind? RequestKind(string text) => text.Trim().ToLowerInvariant() switch
    {
        "heal" or "heal me" or "heal pls" or "heal please" => FellowRequestKind.Heal,
        "stam" or "stam me" or "stamina" => FellowRequestKind.Stamina,
        "mana" or "mana me" => FellowRequestKind.Mana,
        "buff" or "buffs" or "buff me" or "rebuff" => FellowRequestKind.Buffs,
        _ => null,
    };

    private void OnRequest(BotContext ctx, string name, uint guid, FellowRequestKind kind)
    {
        var fellowship = ctx.Host.SocialFellowship;
        var fellow = guid != 0 ? fellowship?.Find(guid) : null;
        fellow ??= fellowship?.Find(name);
        if (fellow is null) return; // only fellows may ask
        if (_lastRequest.TryGetValue(name, out var last) && ctx.Now - last < RequestCooldown) return;
        _lastRequest[name] = ctx.Now;
        var request = new FellowRequest(kind, fellow.Name, fellow.Guid, ctx.Now);
        bool accepted = ctx.Engine.Modules.OfType<IFellowRequestHandler>().Any(h =>
        {
            try { return h.Accept(ctx, request); }
            catch (Exception) { return false; }
        });
        string what = kind switch { FellowRequestKind.Heal => "heal", FellowRequestKind.Stamina => "restam", FellowRequestKind.Mana => "give mana to", _ => "buff" };
        ctx.Log(this, $"{fellow.Name} asks for {kind}: {(accepted ? "queued" : "nobody can")}");
        ctx.Host.Tell(fellow.Name, accepted ? $"Ok {fellow.Name}, I'll {what} you as soon as I can." : $"Sorry {fellow.Name}, I can't do that right now.");
    }

    // ------------------------------------------------------------------ background

    public override void Background(BotContext ctx)
    {
        var now = ctx.Now;
        var fellowship = ctx.Host.SocialFellowship;
        if (!_haveFellowship || !ReferenceEquals(fellowship, _lastFellowship))
        {
            if (_haveFellowship) OnFellowshipChanged(ctx, _lastFellowship, fellowship);
            _lastFellowship = fellowship;
            _haveFellowship = true;
        }
        if (Settings.AutoFellowList) List.Update(now, fellowship?.Members.Count ?? 0);
    }

    private void OnFellowshipChanged(BotContext ctx, Fellowship? before, Fellowship? after)
    {
        if (after is null)
        {
            if (before is not null) { ctx.Log(this, "You have left the fellowship"); List.Clear(); _pending = null; }
            return;
        }
        if (before is null) return;
        foreach (var gone in before.Members.Where(m => after.Find(m.Guid) is null))
        {
            ctx.Log(this, gone.Name + " has left your fellowship");
            if (List.Count > 0) List.StartCrashTest(gone.Name, ctx.Now);
        }
        foreach (var joined in after.Members.Where(m => before.Find(m.Guid) is null))
        {
            ctx.Log(this, joined.Name + " joined the fellowship");
            if (List.IsOnList(joined.Name)) List.Remove(joined.Name);
            if (_pending is { } p && (p.Guid == joined.Guid || p.Name.Equals(joined.Name, StringComparison.OrdinalIgnoreCase))) _step = Step.Done;
        }
    }

    // ------------------------------------------------------------------ the recruit (RunState)

    public override bool WantsControl(BotContext ctx) => _pending is not null && !ctx.Busy;

    public override void Begin(BotContext ctx)
    {
        _step = Step.Start;
        _next = ctx.Now;
        _giveUp = ctx.Now + SecureTime;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_pending is not { } p) return BotStatus.Done;
        if (ctx.Now >= _giveUp)
        {
            ctx.Log(this, "Recruit timed out", BotLogLevel.Warning);
            _pending = null;
            return BotStatus.Failed;
        }
        if (ctx.Now < _next) return BotStatus.Running;
        switch (_step)
        {
            case Step.Start:
                if (!ValidRecruit(ctx, p)) { _pending = null; return BotStatus.Failed; }
                ctx.Host.Tell(p.Name, $"Hi {p.Name} ! I'm going to recruit you, please stand close to me.");
                _step = Step.Recruit;
                _next = ctx.Now + TimeSpan.FromSeconds(1);
                return BotStatus.Running;
            case Step.Recruit:
                if (!ValidRecruit(ctx, p)) { _pending = null; return BotStatus.Failed; }
                ctx.Log(this, "Recruiting " + p.Name, BotLogLevel.Action);
                ctx.Host.SocialRecruit(p.Guid);
                ctx.Wait(TimeSpan.FromSeconds(1));
                _step = Step.Done;
                _next = ctx.Now + TimeSpan.FromSeconds(4);
                return BotStatus.Running;
            default:
                if (ctx.Host.SocialFellowship?.Find(p.Guid) is null)
                    ctx.Host.Tell(p.Name, "Ok, you should have been recruited by now. If not, try the command again.");
                _pending = null;
                return BotStatus.Done;
        }
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        // Interrupted before the invitation went out: try again when control comes back.
        if (!interrupted || _step != Step.Start) _pending = null;
    }

    /// <summary>ValidRecruit: the player is known and within reach.</summary>
    private bool ValidRecruit(BotContext ctx, Pending p)
    {
        var target = ctx.Host.Find(p.Guid);
        if (target is null || !target.IsPlayer) { ctx.Log(this, p.Name + " is not a valid player object"); return false; }
        if (Distance(ctx.Host.Player, target) is { } d && d > Settings.MaxRecruitRange)
        {
            ctx.Host.Tell(p.Name, "I can't reach you ! Please stand closer to me.");
            return false;
        }
        return true;
    }

    private static float? Distance(WorldObject? a, WorldObject? b) =>
        a?.Position is { } pa && b?.Position is { } pb ? Vector3.Distance(pa.Global, pb.Global) : null;

    private static WorldObject? FindPlayer(BotContext ctx, string name, uint guid)
    {
        if (guid != 0 && ctx.Host.Find(guid) is { IsPlayer: true } byGuid) return byGuid;
        return ctx.Host.Objects.FirstOrDefault(o => o.IsPlayer && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public override void LoadSettings(BotProfile profile)
    {
        base.LoadSettings(profile);
        _pending = null;
    }
}
