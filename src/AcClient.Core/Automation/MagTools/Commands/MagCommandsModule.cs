using System.Globalization;
using System.Text;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Commands;

/// <summary>The "/mt" commands keep no settings; the class is the module's settings slot.</summary>
public sealed class MagCommandSettings
{
}

/// <summary>
/// Mag-Tools' chat commands, "/mt &lt;command&gt;" (after Mag-Tools by Mag-nus): use, select, equip,
/// give, loot, drop, cast, face, jump, movement, combat state, fellowship, vendor lists, opt and
/// the rest, done with the client's own actions. Typed lines reach it through the LifeTank command
/// line ("mt ..."); routes' and metas' chat lines through <see cref="VTank.VTankChatCommands"/>.
/// </summary>
public sealed class MagCommandsModule : MagToolsFeature<MagCommandSettings>, IMacroCommandHandler
{
    public override string Name => "MagCommands";

    /// <summary>How long "/mt face" turns at most before giving up.</summary>
    public static readonly TimeSpan FaceTimeout = TimeSpan.FromSeconds(3);
    /// <summary>"/mt face" is done within this many degrees.</summary>
    public const double FaceTolerance = 4;
    /// <summary>About how fast a character turns (degrees a second), for "/mt movement a|d".</summary>
    public const double TurnRate = 90;

    private readonly List<(uint Item, uint Amount)> _buyList = new();
    private readonly List<uint> _sellList = new();
    private readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);

    // A timed motion: facing a heading, or keys held for a while.
    private DateTime _motionUntil;
    private double? _faceDegrees;
    private bool _motionActive;

    public IReadOnlyList<(uint Item, uint Amount)> BuyList => _buyList;
    public IReadOnlyList<uint> SellList => _sellList;

    public IEnumerable<string> CommandHelp => ["mt <command> : Mag-Tools commands (/mt help)"];

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        if (verb is not ("mt" or "magtools")) return false;
        Run(ctx, string.Join(' ', args), reply);
        return true;
    }

    /// <summary>The commands, one line each, for "/mt help" and the Mag-Tools window.</summary>
    public static readonly (string Command, string Meaning)[] Help =
    [
        ("use[p|i|ip|l|lp] <name> [on <name>]", "use an item (i: carried only, l: on the ground only, p: part of the name)"),
        ("use closestnpc|closestvendor|closestportal", "use the nearest NPC, vendor or portal"),
        ("select[p] <name>", "select an object"),
        ("equip[p] <name> / dequip[p] <name>", "wield or take off a carried item"),
        ("give[p] <item> to <name>", "give an item to a player or NPC"),
        ("loot[p] <name>", "take an item from the open container"),
        ("drop[p] <name>", "drop a carried item"),
        ("cast[p] <spell name or id> [on <name>]", "cast a spell"),
        ("face <degrees>", "turn to a heading (0 north, 90 east)"),
        ("jump[w|x|z|c] [ms] / sjump [ms]", "jump, held for ms (w forward, z/c sideways)"),
        ("movement <w|a|d|z|c> <ms>", "run, turn or sidestep for ms"),
        ("combatstate peace|melee|missile|magic", "change combat mode"),
        ("fellow create <name>|open|close|quit|disband|recruit <name>", "fellowship"),
        ("vendor addbuy[p] <name> [count]|addsell[p] <name>|buy|sell|clearbuy|clearsell", "the open vendor's buy and sell lists"),
        ("logoff / logout", "log out to character select"),
        ("quit / exit", "close the game"),
        ("get xy", "the mouse position in the window"),
        ("dumpspells", "write the spell table to a file"),
        ("opt list|get <name>|set <name> <value>|remember <name>|restore <name>", "Mag-Tools options"),
        ("click yes|no|ok", "answer a confirmation"),
        ("test", "check that the commands are running"),
    ];

    /// <summary>Runs one "/mt" command (the text after "/mt").</summary>
    public void Run(BotContext ctx, string line, Action<string> reply)
    {
        line = line.Trim();
        var host = ctx.Host;
        var (verb, rest) = Split(line);
        switch (verb)
        {
            case "" or "help": foreach (var (c, m) in Help) reply($"/mt {c} : {m}"); ListFeatureCommands(ctx, reply); return;
            case "test": reply($"Mag-Tools commands are running ({MagToolsOptions.For(ctx).Options.Count()} options)."); return;

            case "use" or "usep" or "usei" or "useip" or "usel" or "uselp": Use(ctx, verb, rest, reply); return;
            case "select" or "selectp":
                if (Need(rest, reply, "select") && Found(host, rest, MagSearch.All, verb.EndsWith('p'), reply) is { } sel)
                {
                    if (host.MagSelect(sel.Guid)) reply("Selected " + sel.Name);
                    else WarnOnce(reply, "select", "Selecting isn't available here.");
                }
                return;
            case "equip" or "equipp" or "dequip" or "dequipp": Equip(ctx, verb, rest, reply); return;
            case "give" or "givep": Give(ctx, verb.EndsWith('p'), rest, reply); return;
            case "loot" or "lootp":
                if (Need(rest, reply, "loot") && Found(host, rest, MagSearch.OpenContainer, verb.EndsWith('p'), reply) is { } loot)
                {
                    host.Use(loot.Guid);
                    reply("Looting " + loot.Name);
                }
                return;
            case "drop" or "dropp":
                if (Need(rest, reply, "drop") && Found(host, rest, MagSearch.Inventory, verb.EndsWith('p'), reply) is { } drop)
                {
                    host.MagDrop(drop.Guid);
                    reply("Dropping " + drop.Name);
                }
                return;
            case "cast" or "castp": Cast(ctx, verb.EndsWith('p'), rest, reply); return;

            case "face": Face(ctx, rest, reply); return;
            case "jump" or "sjump" or "jumpw" or "jumpx" or "jumpz" or "jumpc" or "sjumpw" or "sjumpx" or "sjumpz" or "sjumpc": Jump(ctx, verb, rest, reply); return;
            case "movement": Movement(ctx, rest, reply); return;
            case "combatstate": CombatState(host, rest, reply); return;
            case "fellow": Fellow(ctx, rest, reply); return;
            case "trade": WarnOnce(reply, "trade", "Secure trade isn't in Virindi yet: \"/mt trade\" is skipped."); return;
            case "vendor": Vendor(ctx, rest, reply); return;
            case "click":
                if (!host.MagClick(rest.ToLowerInvariant())) WarnOnce(reply, "click", "There's no confirmation to answer.");
                return;

            case "logoff" or "logout": host.SocialLogOut("/mt " + verb); return;
            case "quit" or "exit":
                if (!host.MagQuit()) WarnOnce(reply, "quit", "Closing the game isn't available here.");
                return;
            case "get" when rest.Equals("xy", StringComparison.OrdinalIgnoreCase):
                reply(host.MagCursor is { } xy ? $"Current cursor position: {xy.X},{xy.Y}" : "The cursor position isn't known.");
                return;
            case "dumpspells": DumpSpells(host, reply); return;
            case "opt" or "option": Opt(ctx, rest, reply); return;
            case "send" or "client":
                WarnOnce(reply, verb, $"\"/mt {verb}\" presses keys in or moves the old game window; Virindi has no such window, so it's skipped.");
                return;
        }
        if (MagToolsOptions.For(ctx).TryCommand(ctx, verb, Words(rest), reply)) return;
        reply($"Unknown Mag-Tools command \"/mt {line}\" (/mt help lists them).");
    }

    // ------------------------------------------------------------------ objects

    private static void Use(BotContext ctx, string verb, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        if (!Need(rest, reply, verb)) return;
        bool partial = verb.EndsWith('p');
        var where = verb.StartsWith("usei") ? MagSearch.Inventory : verb.StartsWith("usel") ? MagSearch.Landscape : MagSearch.Inventory | MagSearch.Landscape;
        int on = rest.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
        if (on < 0)
        {
            var target = rest.ToLowerInvariant() switch
            {
                "closestnpc" => MagFinder.Closest(host, VTankObjectClass.Npc),
                "closestvendor" => MagFinder.Closest(host, VTankObjectClass.Vendor),
                "closestportal" => MagFinder.Closest(host, VTankObjectClass.Portal),
                _ => MagFinder.Find(host, rest, where, partial),
            };
            if (target is null) { reply($"Nothing called \"{rest}\" to use."); return; }
            host.Use(target.Guid);
            reply("Using " + target.Name);
            return;
        }
        // "A on B": A is carried; B may be carried or around.
        string first = rest[..on].Trim(), second = rest[(on + 4)..].Trim();
        var a = MagFinder.Find(host, first, where & MagSearch.Inventory, partial);
        if (a is null) { reply($"Nothing called \"{first}\" to use."); return; }
        var b = MagFinder.Find(host, second, where, partial, skip: a.Guid);
        if (b is null) { reply($"Nothing called \"{second}\" to use {a.Name} on."); return; }
        host.UseWithTarget(a.Guid, b.Guid);
        reply($"Using {a.Name} on {b.Name}");
    }

    private static void Equip(BotContext ctx, string verb, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        if (!Need(rest, reply, verb)) return;
        bool off = verb.StartsWith("de"), partial = verb.EndsWith('p');
        // Using a carried item wields it, using a worn one takes it off: as the game does on a double-click.
        var item = Belongings.Items(host)
            .Where(o => Belongings.IsWorn(host, o) == off)
            .OrderBy(o => o.Name.Equals(rest, StringComparison.OrdinalIgnoreCase) ? 0 : o.Name.StartsWith(rest, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .FirstOrDefault(o => o.Name.Equals(rest, StringComparison.OrdinalIgnoreCase) || (partial && o.Name.Contains(rest, StringComparison.OrdinalIgnoreCase)));
        if (item is null) { reply(off ? $"Nothing worn called \"{rest}\"." : $"Nothing carried and not worn called \"{rest}\"."); return; }
        host.Use(item.Guid);
        reply((off ? "Taking off " : "Wielding ") + item.Name);
    }

    private static void Give(BotContext ctx, bool partial, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        int to = rest.IndexOf(" to ", StringComparison.OrdinalIgnoreCase);
        if (to < 0) { reply("Use: /mt give <item> to <name>"); return; }
        string first = rest[..to].Trim(), second = rest[(to + 4)..].Trim();
        var item = MagFinder.Find(host, first, MagSearch.Inventory, partial);
        if (item is null) { reply($"Nothing carried called \"{first}\"."); return; }
        var who = MagFinder.Find(host, second, MagSearch.Landscape, partial);
        if (who is null) { reply($"No one called \"{second}\" nearby."); return; }
        host.Give(who.Guid, item.Guid, Math.Max(1, item.Details.StackSize ?? 1));
        reply($"Giving {item.Name} to {who.Name}");
    }

    private static void Cast(BotContext ctx, bool partial, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        if (!Need(rest, reply, "cast")) return;
        string spellText = rest, targetText = "";
        int on = rest.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
        if (on > 0) { spellText = rest[..on].Trim(); targetText = rest[(on + 4)..].Trim(); }
        var spell = FindSpell(host, spellText, partial);
        if (spell is null) { reply($"No spell \"{spellText}\"."); return; }
        uint? target = null;
        if (targetText.Length > 0)
        {
            if (MagFinder.Find(host, targetText, MagSearch.All, partial) is not { } t) { reply($"Nothing called \"{targetText}\" to cast on."); return; }
            target = t.Guid;
        }
        host.Cast(spell.Id, target);
        reply("Casting " + spell.Name + (target is { } g && host.Find(g) is { } o ? " on " + o.Name : ""));
    }

    /// <summary>A spell by id, or by name (exact; for "castp" a known spell whose name contains the text, else any).</summary>
    public static SpellInfo? FindSpell(IBotHost host, string text, bool partial)
    {
        var table = host.BuffsSpellTable;
        if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
            return table.TryGetValue(id, out var byId) ? byId : null;
        var exact = table.Values.Where(s => s.Name.Equals(text, StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = exact.Count > 0 || !partial ? exact : table.Values.Where(s => s.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        return pool.OrderByDescending(s => host.Spellbook.Knows(s.Id)).ThenBy(s => s.Id).FirstOrDefault();
    }

    // ------------------------------------------------------------------ moving

    private void Face(BotContext ctx, string rest, Action<string> reply)
    {
        if (!double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out double degrees)) { reply("Use: /mt face <degrees>"); return; }
        degrees = ((degrees % 360) + 360) % 360;
        _faceDegrees = degrees;
        _motionActive = true;
        _motionUntil = ctx.Now + FaceTimeout;
        ctx.Host.Steering.Steer((float)(degrees * Math.PI / 180), run: false);
        reply($"Facing {degrees:0}°");
    }

    private void Jump(BotContext ctx, string verb, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        double ms = double.TryParse(Words(rest).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : 0;
        if (verb.StartsWith('s')) WarnOnce(reply, "sjump", "Shift (walking) jumps aren't separate here: a normal jump is done.");
        // While the jump is held: run forward (w), or sidestep left (z) or right (c).
        char dir = verb.Length > (verb.StartsWith('s') ? 5 : 4) ? verb[^1] : ' ';
        if (dir is 'w' or 'z' or 'c' && CurrentHeading(host) is { } heading)
        {
            host.Steering.Steer(heading, run: dir == 'w');
            if (dir != 'w') host.NavStrafe(dir == 'z' ? -1 : 1);
            _faceDegrees = null;
            _motionActive = true;
            _motionUntil = ctx.Now + TimeSpan.FromMilliseconds(Math.Max(ms, 0) + 1000);
        }
        else if (dir == 'x') WarnOnce(reply, "jumpx", "Jumping backwards isn't supported: jumping in place.");
        host.NavJump((float)Math.Clamp(ms / 1000.0, 0, 1));
    }

    private void Movement(BotContext ctx, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        var words = Words(rest);
        if (words.Count != 2 || words[0].Length != 1 || !double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms))
        {
            reply("Use: /mt movement <w|a|d|z|c> <ms>");
            return;
        }
        if (CurrentHeading(host) is not { } heading) { reply("Can't move: the character isn't placed yet."); return; }
        char key = char.ToLowerInvariant(words[0][0]);
        switch (key)
        {
            case 'w': host.Steering.Steer(heading, run: true); break;
            case 'a' or 'd':
                // Turning: aim at where the turn would end.
                double turn = TurnRate * ms / 1000.0 * (key == 'a' ? -1 : 1);
                host.Steering.Steer((float)(heading + turn * Math.PI / 180), run: false);
                break;
            case 'z' or 'c':
                host.Steering.Steer(heading, run: false);
                host.NavStrafe(key == 'z' ? -1 : 1);
                break;
            default:
                WarnOnce(reply, "movement:" + key, $"\"/mt movement {key}\" isn't supported (w, a, d, z and c are).");
                return;
        }
        _faceDegrees = null;
        _motionActive = true;
        _motionUntil = ctx.Now + TimeSpan.FromMilliseconds(Math.Max(0, ms));
    }

    private static float? CurrentHeading(IBotHost host) => (host.NavPosition ?? host.Player?.Position)?.Heading;

    public override void Background(BotContext ctx)
    {
        if (!_motionActive) return;
        var host = ctx.Host;
        bool done = ctx.Now >= _motionUntil;
        if (!done && _faceDegrees is { } want && CurrentHeading(host) is { } h)
        {
            double now = h * 180 / Math.PI, diff = Math.Abs(((want - now) % 360 + 540) % 360 - 180);
            done = diff <= FaceTolerance;
        }
        if (!done) return;
        host.NavStrafe(0);
        host.Steering.Stop();
        _motionActive = false;
        _faceDegrees = null;
    }

    private static void CombatState(IBotHost host, string rest, Action<string> reply)
    {
        CombatMode? mode = rest.Trim().ToLowerInvariant() switch
        {
            "peace" => CombatMode.NonCombat,
            "melee" => CombatMode.Melee,
            "missile" => CombatMode.Missile,
            "magic" => CombatMode.Magic,
            _ => null,
        };
        if (mode is null) { reply("Use: /mt combatstate peace|melee|missile|magic"); return; }
        host.SetCombatMode(mode.Value);
    }

    // ------------------------------------------------------------------ fellowship and vendors

    private static void Fellow(BotContext ctx, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        var (sub, arg) = Split(rest);
        switch (sub)
        {
            case "create" when arg.Length > 0: host.MagFellowCreate(arg); reply("Creating fellowship " + arg); break;
            case "open": host.MagFellowOpen(true); break;
            case "close": host.MagFellowOpen(false); break;
            case "quit": host.MagFellowQuit(disband: false); break;
            case "disband": host.MagFellowQuit(disband: true); break;
            case "recruit" when arg.Length > 0:
                if (MagFinder.Find(host, arg, MagSearch.Landscape, partial: false) is { IsPlayer: true } who) { host.SocialRecruit(who.Guid); reply("Recruiting " + who.Name); }
                else reply($"No player called \"{arg}\" nearby.");
                break;
            default: reply("Use: /mt fellow create <name>|open|close|quit|disband|recruit <name>"); break;
        }
    }

    private void Vendor(BotContext ctx, string rest, Action<string> reply)
    {
        var host = ctx.Host;
        if (host.MagVendor is not { } shop) { reply("No vendor is open."); return; }
        var (sub, arg) = Split(rest);
        switch (sub)
        {
            case "addbuy" or "addbuyp":
            {
                // An optional count after the name: "addbuy Mana Scarab 10".
                uint count = 1;
                var words = Words(arg);
                if (words.Count > 1 && uint.TryParse(words[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint n) && n > 0)
                {
                    count = n;
                    arg = string.Join(' ', words.Take(words.Count - 1));
                }
                var item = shop.Items.Select(i => i.Item)
                    .FirstOrDefault(o => o.Name.Equals(arg, StringComparison.OrdinalIgnoreCase))
                    ?? (sub.EndsWith('p') ? shop.Items.Select(i => i.Item).FirstOrDefault(o => o.Name.Contains(arg, StringComparison.OrdinalIgnoreCase)) : null);
                if (item is null) { reply($"The vendor doesn't sell \"{arg}\"."); return; }
                _buyList.Add((item.Guid, count));
                reply($"Buy list: {count} {item.Name}");
                return;
            }
            case "addsell" or "addsellp":
            {
                if (MagFinder.Find(host, arg, MagSearch.Inventory, sub.EndsWith('p')) is not { } item) { reply($"Nothing carried called \"{arg}\"."); return; }
                if (!_sellList.Contains(item.Guid)) _sellList.Add(item.Guid);
                reply("Sell list: " + item.Name);
                return;
            }
            case "buy" or "buyall":
                if (_buyList.Count == 0) { reply("The buy list is empty."); return; }
                host.MagVendorBuy(_buyList.Select(b => (b.Amount, b.Item)).ToList());
                _buyList.Clear();
                return;
            case "sell" or "sellall":
                if (_sellList.Count == 0) { reply("The sell list is empty."); return; }
                host.MagVendorSell(_sellList.Select(g => ((uint)Math.Max(1, host.Find(g)?.Details.StackSize ?? 1), g)).ToList());
                _sellList.Clear();
                return;
            case "clearbuy": _buyList.Clear(); return;
            case "clearsell": _sellList.Clear(); return;
            default: reply("Use: /mt vendor addbuy[p] <name> [count]|addsell[p] <name>|buy|sell|clearbuy|clearsell"); return;
        }
    }

    // ------------------------------------------------------------------ options and the rest

    private static void Opt(BotContext ctx, string rest, Action<string> reply)
    {
        var options = MagToolsOptions.For(ctx);
        var (sub, arg) = Split(rest);
        string name = arg.Split(' ', 2)[0];
        switch (sub)
        {
            case "list":
                if (!options.Options.Any()) reply("No Mag-Tools options yet.");
                foreach (var o in options.Options) reply($"{o.Name} <{o.Type}>");
                return;
            case "get":
                reply(options.Find(name) is { } got ? $"{got.Name} = {got.Get()}" : $"No option \"{name}\".");
                return;
            case "set":
            {
                string value = arg.Length > name.Length ? arg[name.Length..].Trim() : "";
                if (options.Find(name) is not { } o) { reply($"No option \"{name}\"."); return; }
                reply(o.Set(value) ? $"{o.Name} = {o.Get()}" : $"\"{value}\" isn't a {o.Type} for {o.Name}.");
                return;
            }
            case "remember":
                reply(options.Remember(name) is { } kept ? $"Remembered {name} = {kept}" : $"No option \"{name}\".");
                return;
            case "restore":
                reply(options.Restore(name) is { } back ? $"Restored {name} = {back}" : $"Nothing remembered for \"{name}\".");
                return;
            default:
                reply("Use: /mt opt list|get <name>|set <name> <value>|remember <name>|restore <name>");
                return;
        }
    }

    private static void ListFeatureCommands(BotContext ctx, Action<string> reply)
    {
        foreach (var (name, help) in MagToolsOptions.For(ctx).Commands) reply($"/mt {name} : {help}");
    }

    private static void DumpSpells(IBotHost host, Action<string> reply)
    {
        var table = host.BuffsSpellTable;
        if (table.Count == 0) { reply("The spell table isn't loaded."); return; }
        try
        {
            Directory.CreateDirectory(host.MagDumpFolder);
            string path = Path.Combine(host.MagDumpFolder, "mt spelldump.txt");
            var text = new StringBuilder();
            foreach (var s in table.Values.OrderBy(s => s.Id))
                text.Append(s.Id).Append('\t').Append(s.Name).Append('\t').Append(s.School).Append('\t').Append(s.Level).Append('\n');
            File.WriteAllText(path, text.ToString());
            reply($"Wrote {table.Count} spells to {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reply("Couldn't write the spell dump: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ helpers

    private static WorldObject? Found(IBotHost host, string name, MagSearch where, bool partial, Action<string> reply)
    {
        var o = MagFinder.Find(host, name, where, partial);
        if (o is null) reply($"Nothing called \"{name}\".");
        return o;
    }

    private static bool Need(string rest, Action<string> reply, string verb)
    {
        if (rest.Length > 0) return true;
        reply($"/mt {verb} needs a name.");
        return false;
    }

    private void WarnOnce(Action<string> reply, string key, string text)
    {
        if (_warned.Add(key)) reply(text);
    }

    private static (string Verb, string Tail) Split(string text)
    {
        text = text.Trim();
        int space = text.IndexOf(' ');
        return space < 0 ? (text.ToLowerInvariant(), "") : (text[..space].ToLowerInvariant(), text[(space + 1)..].Trim());
    }

    private static List<string> Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
}
