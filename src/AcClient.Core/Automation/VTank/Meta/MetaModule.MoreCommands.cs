using System.Globalization;
using System.Text.RegularExpressions;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.MagTools.Commands;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>The rarer "/vt" and "/ub" commands, and the Client Dialog Popup condition.</summary>
public sealed partial class MetaModule
{
    // ------------------------------------------------------------------ Client Dialog Popup

    /// <summary>The questions the server put up (craft chance, swearing allegiance...) since the last pass.</summary>
    private readonly List<string> _dialogs = [];

    /// <summary>
    /// A question popped up since the last pass; when the condition holds a text, one that matches it.
    /// The VirindiTank here has no such condition to compare with, so that reading of its data is a guess.
    /// </summary>
    private bool DialogShown(MetaCondition c)
    {
        if (_dialogs.Count == 0) return false;
        string pattern = c.Pattern;
        if (pattern.Length == 0 || c.Data.Kind != MetaValueKind.String && !c.Args.ContainsKey("p")) return true;
        try { return _dialogs.Any(d => System.Text.RegularExpressions.Regex.IsMatch(d, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250))); }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            Warn("dialog:" + pattern, $"Client Dialog Popup: {e.Message}");
            return false;
        }
    }

    // ------------------------------------------------------------------ "/vt"

    private bool MoreVt(BotContext ctx, string verb, string rest)
    {
        switch (verb)
        {
            case "addnavcheckpoint": AddNavPoint(ctx, verb, rest, NavWaypointKind.Checkpoint); return true;
            case "addnavjump": AddNavJump(ctx, rest); return true;
            case "reverseroute":
                if (ctx.TryModule<NavModule>() is { Route.Count: > 0 } nav)
                {
                    nav.Route.Reverse();
                    nav.SetRoute(nav.Route);
                    Note("Route reversed", BotLogLevel.Action);
                }
                else Note("/vt reverseroute: no route loaded.", BotLogLevel.Warning);
                return true;
            case "tapjump": ctx.TryModule<JumpModule>()?.Jump(ctx, new JumpOrder(null, 0)); return true;
            case "fakedeath": if (Listening) _died = true; return true;
            case "equipitemsfor": EquipFor(ctx, rest); return true;
            case "deletemonster": DeleteMonster(ctx, rest); return true;
            case "testitem": TestItem(ctx); return true;
            case "dumpspells": ctx.TryModule<MagCommandsModule>()?.Run(ctx, "dumpspells", line => Note(line)); return true;
            case "refresh": Reply(ctx, "Files are read from the folder each time, so there is nothing to refresh."); return true;
            case "settings" or "meta" or "nav" or "loot" when Split(rest).Verb is "save" or "savechar" or "new":
                Warn($"vt:{verb}:save", $"/vt {verb} {Split(rest).Verb}: LifeTank keeps its settings and route by itself and doesn't write VirindiTank's files (skipped).");
                return true;
            default: return false;
        }
    }

    /// <summary>"/vt addnavpt [coords]": a point at that place, or where the character stands.</summary>
    private NavWaypoint? AddNavPoint(BotContext ctx, string verb, string rest, NavWaypointKind kind)
    {
        if (ctx.TryModule<NavModule>() is not { } nav) return null;
        Position? place = rest.Length == 0 ? ctx.Host.NavPosition
            : MetaFunctions.ParseCoordinates(rest) is { } spot ? VTankNav.ToPosition(spot.EastWest, spot.NorthSouth, spot.Z) : null;
        if (place is not { } p)
        {
            Note(rest.Length == 0 ? $"/vt {verb}: the character isn't placed yet." : $"/vt {verb}: \"{rest}\" isn't a place.", BotLogLevel.Warning);
            return null;
        }
        nav.AddPoint(p);
        var point = nav.Route.Waypoints[^1];
        point.Kind = kind;
        if (kind == NavWaypointKind.Checkpoint) point.Name = "Checkpoint";
        return point;
    }

    private void AddNavJump(BotContext ctx, string rest)
    {
        // A strafing jump would land elsewhere than a straight one: better none than the wrong one.
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 3 && !words[3].Equals("forward", StringComparison.OrdinalIgnoreCase) || !VTankChatCommands.TryParseJump("/vt jump " + rest, out var jump))
        {
            Note("Use /vt addnavjump <heading> [shift: true or false] [milliseconds]; a route can't jump sideways here.", BotLogLevel.Warning);
            return;
        }
        if (AddNavPoint(ctx, "addnavjump", "", NavWaypointKind.Jump) is not { } point) return;
        point.Heading = jump.Heading;
        point.Shift = jump.Shift;
        point.HoldMs = Math.Clamp(jump.Milliseconds, 0, 1000);
        point.Name = $"Jump {jump.Heading:0}°";
    }

    /// <summary>"/vt equipitemsfor &lt;monster&gt;": the weapon and second item its line in the monster list names.</summary>
    private void EquipFor(BotContext ctx, string monster)
    {
        if (ctx.TryModule<CombatModule>() is not { } combat) return;
        if (monster.Length == 0) { Note("Use /vt equipitemsfor <monster name>.", BotLogLevel.Warning); return; }
        var ids = combat.Targets.Entry(monster) is { } entry ? new[] { entry.PrimaryGuid, entry.SecondaryGuid }.Where(id => id != 0).ToList() : [];
        if (ids.Count == 0) { Note($"The monster list names no items for {monster}.", BotLogLevel.Warning); return; }
        foreach (uint id in ids)
        {
            if (ctx.Host.Find(id) is not { } item || !ctx.Host.LootIsCarried(id)) { Note($"An item set for {monster} isn't carried.", BotLogLevel.Warning); continue; }
            if (ItemProfiles.IsWorn(ctx.Host, item)) continue;
            ctx.Host.Wield(id, item.Details.ValidLocations);
            Note($"Equipping {item.Name} for {monster}", BotLogLevel.Action);
        }
    }

    private void DeleteMonster(BotContext ctx, string name)
    {
        if (ctx.TryModule<CombatModule>() is not { } combat) return;
        if (name.Length == 0 && ctx.Host.ExprSelected is { } id) name = ctx.Host.Find(id)?.Name ?? "";
        if (name.Length == 0) { Note("Select a monster, then do /vt deletemonster.", BotLogLevel.Warning); return; }
        int gone = combat.Settings.Monsters.RemoveAll(m => m.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
        if (gone > 0) combat.ListEdited();
        Note(gone > 0 ? $"{name} taken off the monster list" : $"{name} isn't on the monster list", gone > 0 ? BotLogLevel.Action : BotLogLevel.Warning);
    }

    /// <summary>"/vt testitem": what the loot profile says of the selected item.</summary>
    private void TestItem(BotContext ctx)
    {
        if (ctx.Host.ExprSelected is not { } id || ctx.Host.Find(id) is not { } item) { Reply(ctx, "Select an item, then do /vt testitem."); return; }
        if (ctx.TryModule<LootModule>()?.Profile is not { } profile) { Reply(ctx, "No loot profile is loaded."); return; }
        var verdict = ItemProfiles.Prepare(ctx.Host, new VTankLootEvaluator(profile)).Decide(ItemProfiles.Item(ctx.Host, item));
        if (!verdict.NeedsAppraisal) { Reply(ctx, $"{item.Name}: {verdict.Reason}"); return; }
        ctx.Host.Appraise(id);
        Reply(ctx, $"{item.Name} has to be identified first; asked for it, so try again in a moment.");
    }

    // ------------------------------------------------------------------ "/ub"

    private bool MoreUb(BotContext ctx, string verb, string rest)
    {
        var host = ctx.Host;
        switch (verb)
        {
            case "delay": Delay(ctx, rest); return true;
            case "count": Count(ctx, rest); return true;
            case "autocram": StartCram(ctx); return true;
            case "closestportal": UsePortal(ctx, null); return true;
            case "close": Close(ctx, rest.ToLowerInvariant()); return true;
            case "simplejump":
            {
                double held = double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) ? ms : 0;
                ctx.TryModule<JumpModule>()?.Jump(ctx, new JumpOrder(null, Math.Clamp(held, 0, 1000)));
                return true;
            }
            case "setmotion":
            {
                var (motion, on) = Split(rest);
                if (on is "0" or "1") Evaluate($"setmotion[`{motion.Replace("`", "")}`,{on}]");
                else Note("Use /ub setmotion Forward 0|1.", BotLogLevel.Warning);
                return true;
            }
            case "clearmotion": Evaluate("clearmotion[]"); return true;
            case "listvars": ListVariables(ctx, "", v => v.Memory); return true;
            case "listgvars": ListVariables(ctx, "server ", v => v.Global); return true;
            case "quests" when Split(rest) is ("check", { Length: > 0 } flag): CheckQuest(ctx, flag); return true;
            case "vitae": Tell(ctx, $"My vitae is {Text(Evaluate("vitae[]") ?? 0)}%", think: true); return true;
            case "pos": Tell(ctx, host.NavPosition is { } p ? $"{NavGeometry.Coords(p)}, cell 0x{p.Cell:X8}, {p.Local.X:0.##} {p.Local.Y:0.##} {p.Local.Z:0.##}" : "Position unknown."); return true;
            case "id": Tell(ctx, host.ExprSelected is { } id ? $"Id: {unchecked((int)id)} ( 0x{id:X8} )" : "Id: No object selected"); return true;
            case "date":
                try { Tell(ctx, "Current Date: " + ctx.Now.ToLocalTime().ToString(rest.Length > 0 ? rest : "dddd dd MMMM HH:mm:ss", CultureInfo.CurrentCulture)); }
                catch (FormatException) { Note($"/ub date: \"{rest}\" isn't a date format.", BotLogLevel.Warning); }
                return true;
            case "netclients": Tell(ctx, $"{Link?.Others().Count ?? 0} other Virindi client(s) on this PC."); return true;
            case "swearallegiance" or "swearallegiancep" or "breakallegiance" or "breakallegiancep": Allegiance(ctx, verb, rest); return true;
            default: return false;
        }
    }

    /// <summary>A line UtilityBelt puts in the chat window: seen by the player only, and by the running meta.</summary>
    private void Tell(BotContext ctx, string text, bool think = false)
    {
        // UtilityBelt "thinks" with a tell to oneself. Here nothing is sent; the meta sees the line as it would read.
        string line = think ? $"You think, \"{text}\"" : "[UB] " + text;
        if (Listening) _chat.Add(new Messages.ChatLine(Messages.ChatMessageType.System, "", line));
        ctx.Host.Notify(line);
    }

    /// <summary>Starts giving by a profile, for actiontrygiveprofile[]. False when that couldn't be started.</summary>
    internal bool GiveProfile(BotContext ctx, string profile, string target)
    {
        if (ctx.TryModule<UtilityItemsModule>() is not { Pending: false } items) return false;
        items.Command(ctx, "ig", $"{profile} to {target}");
        return items.Pending;
    }

    private readonly List<(DateTime At, uint For, string Command)> _delayed = [];
    private const int MaxDelayed = 100;

    private void Delay(BotContext ctx, string rest)
    {
        var (time, command) = Split(rest);
        if (!double.TryParse(time, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || ms is not (>= 0 and <= 86_400_000) || !command.StartsWith('/'))
        {
            // Without a slash it would be said aloud.
            Note("Use /ub delay <milliseconds> </command>.", BotLogLevel.Warning);
            return;
        }
        if (ctx.Host.PlayerGuid is not { } me) return;
        if (_delayed.Count >= MaxDelayed) { Warn("delay", $"/ub delay: {MaxDelayed} commands are waiting already."); return; }
        _delayed.Add((ctx.Now.AddMilliseconds(ms), me, command));
    }

    private void StepDelayed(BotContext ctx)
    {
        if (_delayed.Count == 0) return;
        _delayed.RemoveAll(d => d.For != ctx.Host.PlayerGuid); // logged out, or another character
        foreach (var due in _delayed.Where(d => d.At <= ctx.Now).OrderBy(d => d.At).ToList())
        {
            _delayed.Remove(due);
            Command(ctx, due.Command);
        }
    }

    /// <summary>"/ub count item &lt;regex&gt; | profile &lt;file&gt; | player &lt;metres&gt; [think]", answered in UtilityBelt's words.</summary>
    private void Count(BotContext ctx, string rest)
    {
        bool think = false;
        while (rest.Split(' ')[^1].ToLowerInvariant() is "think" or "debug" && rest.LastIndexOf(' ') is > 0 and var at)
        {
            think |= rest.EndsWith("think", StringComparison.OrdinalIgnoreCase);
            rest = rest[..at].TrimEnd();
        }
        var (kind, name) = Split(rest);
        name = name.Trim().Trim('"');
        try
        {
            switch (kind)
            {
                case "item" when name.Length > 0:
                    var wanted = new Regex(name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
                    CountItems(ctx, name, CarriedItems.All(ctx.Host).Where(o => wanted.IsMatch(o.Name)), think);
                    return;
                case "profile" when name.Length > 0:
                    string path = UtilityProfiles.Find(ctx.Host, ctx.TryModule<UtilityItemsModule>()?.Settings.Folder ?? UtilityProfiles.DefaultFolder, "itemgiver", [name], Settings.Folder)
                        ?? throw new FormatException($"no profile named {name}.");
                    var profile = UtilityProfiles.Load(ctx.Host, path);
                    int unknown = 0;
                    var kept = new List<WorldObject>();
                    foreach (var item in ItemProfiles.LooseItems(ctx.Host))
                    {
                        var (rule, known) = UtilityProfiles.FirstRule(profile, ItemProfiles.Item(ctx.Host, item));
                        if (!known) unknown++;
                        else if (rule is not null && rule.Action != VTankLootAction.NoLoot) kept.Add(item);
                    }
                    CountItems(ctx, name, kept, think);
                    if (unknown > 0) Note($"/ub count: {unknown} item(s) aren't identified yet and weren't counted.", BotLogLevel.Warning);
                    return;
                case "player" when double.TryParse(name, NumberStyles.Float, CultureInfo.InvariantCulture, out double range):
                    int players = ctx.Host.NavPosition is not { } me ? 0 : ctx.Host.Objects.Count(o => o.Guid != ctx.Host.PlayerGuid && o.IsInWorld
                        && MetaObjectClass.Of(o) == MetaObjectClass.Player && NavGeometry.Distance2D(me, o.Position!.Value) <= range);
                    Tell(ctx, $"Player Count: {players}", think);
                    return;
            }
            throw new FormatException("use /ub count item <name> | profile <file> | player <metres> [think].");
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException or FormatException or IOException or UnauthorizedAccessException)
        {
            Note("/ub count: " + e.Message, BotLogLevel.Warning);
        }
    }

    private void CountItems(BotContext ctx, string what, IEnumerable<WorldObject> items, bool think)
    {
        var totals = items.GroupBy(o => o.Name).Select(g => (Name: g.Key, Count: g.Sum(ItemProfiles.Count))).ToList();
        if (totals.Count == 0) Tell(ctx, $"Item Count: {what} - 0", think);
        foreach (var (name, count) in totals) Tell(ctx, $"Item Count: {name} - {count}", think);
        Tell(ctx, $"Total Item Count: {totals.Sum(t => t.Count)}", think);
    }

    /// <summary>"/ub close corpse|chest": closes the container that is open, if it is one of those; with no word, any.</summary>
    private void Close(BotContext ctx, string kind)
    {
        if (ctx.Host.ExprOpenContainer is not { } open || ctx.Host.Find(open) is not { } o) { Tell(ctx, "No container is currently open."); return; }
        int type = MetaObjectClass.Of(o);
        if (kind.Length == 0 || kind == "corpse" && type == MetaObjectClass.Corpse || kind == "chest" && type == MetaObjectClass.Container) ctx.Host.LootClose(open);
        else Note($"/ub close {kind}: what is open is {o.Name}.", BotLogLevel.Warning);
    }

    private void ListVariables(BotContext ctx, string kind, Func<MetaVariables, MetaVariableScope> scope)
    {
        if (Expressions is not MetaExpressionBridge bridge) { Note("No expression engine: no variables.", BotLogLevel.Warning); return; }
        var set = scope(bridge.Engine.Variables).Snapshot();
        Reply(ctx, set.Count == 0 ? $"No {kind}variables are set." : $"{set.Count} {kind}variable(s):");
        foreach (var (name, value) in set.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) Reply(ctx, $"{name} = {Text(value)}");
    }

    private void ListUbOptions(BotContext ctx)
    {
        var set = _otherOptions.Where(o => o.Key.StartsWith("ub:", StringComparison.OrdinalIgnoreCase)).Select(o => $"{o.Key[3..]} = {o.Value}").Order().ToList();
        if (set.Count == 0) Reply(ctx, "No UtilityBelt options have been set.");
        foreach (string line in set) Reply(ctx, line);
    }

    private void CheckQuest(BotContext ctx, string flag)
    {
        if (ctx.Host.ExprQuests is not { HasQuestData: true } log) { Tell(ctx, "The quest list isn't known yet: do /myquests first."); return; }
        Tell(ctx, log.Find(flag) is not { } q ? $"Quest {flag}: never done"
            : $"Quest {q.Name}: done {q.Solves}{(q.MaxSolves > 0 ? $" of {q.MaxSolves}" : "")} time(s), {(Expressions?.IsTrue(Evaluate($"getqueststatus[`{q.Name.Replace("`", "")}`]") ?? 0) == true ? "ready" : "not ready")}");
    }

    private void Allegiance(BotContext ctx, string verb, string name)
    {
        bool swear = verb.StartsWith("swear"), part = verb.EndsWith("ep");
        var who = name.Length == 0 ? ctx.Host.ExprSelected is { } id ? ctx.Host.Find(id) : null
            : VTankChatCommands.Find(ctx.Host, name, inventory: false, ground: true, partial: part);
        // Only ever a player, so a slip of the name can't pick a creature.
        if (who is null || who.Guid == ctx.Host.PlayerGuid || MetaObjectClass.Of(who) != MetaObjectClass.Player)
            Note($"/ub {verb}: no such player nearby.", BotLogLevel.Warning);
        else if (ctx.Host.MetaAllegiance(who.Guid, swear)) Note(swear ? $"Swearing allegiance to {who.Name}" : $"Breaking allegiance from {who.Name}", BotLogLevel.Action);
        else Warn(verb, $"/ub {verb} isn't available here.");
    }

    // ------------------------------------------------------------------ "/ub autocram"

    private Queue<uint>? _cram;
    private uint _cramFor;
    private int _crammed;
    private DateTime _nextCram;
    private static readonly TimeSpan CramSpacing = TimeSpan.FromSeconds(0.4);

    /// <summary>Moves the loose items in the main pack to side packs with room, once each. Foci stay: they take a pack's place, not an item's.</summary>
    private void StartCram(BotContext ctx)
    {
        if (_cram is not null || ctx.Host.PlayerGuid is not { } me) return;
        _cram = new(ItemProfiles.LooseItems(ctx.Host)
            .Where(o => o.ContainerId == me && (o.DescriptionFlags & World.Interaction.ObjectDescriptionFlags.RequiresPackSlot) == 0).Select(o => o.Guid));
        _cramFor = me;
        _crammed = 0;
    }

    private void StepCram(BotContext ctx)
    {
        if (_cram is not { } left || ctx.Now < _nextCram || ctx.Busy) return;
        if (ctx.Host.PlayerGuid != _cramFor) { _cram = null; return; }
        uint pack = ItemToolsHostInfo.Packs(ctx.Host).Skip(1).FirstOrDefault(p => ctx.Host.ItemsFreeSlots(p) > 0);
        while (pack != 0 && left.TryDequeue(out uint id))
        {
            if (ctx.Host.Find(id) is not { } item || item.ContainerId != _cramFor || ItemProfiles.IsWorn(ctx.Host, item)) continue;
            ctx.Host.MoveItem(id, pack);
            _crammed++;
            _nextCram = ctx.Now + CramSpacing;
            return;
        }
        _cram = null;
        Tell(ctx, $"AutoCram finished: {_crammed} item(s) moved{(left.Count > 0 ? $", {left.Count} left as the side packs are full" : "")}.");
    }
}
