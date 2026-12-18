using System.Globalization;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;

namespace AcClient.Core.Automation.VTank;

/// <summary>
/// The plugin commands VirindiTank routes (and metas) put in chat lines, done by LifeTank itself
/// since those plugins aren't here: "/ub use", "/mt use" (UtilityBelt, Mag-Tools), "/vt nav load",
/// "/vt jump", "/vt start" and "/vt stop". Anything else is left to the chat box.
/// </summary>
public static class VTankChatCommands
{
    /// <summary>How far away a "/ub use" looks for an object on the ground.</summary>
    public const float UseRange = 60f;

    /// <summary>A "/vt jump" line: heading (degrees), shift held, milliseconds held.</summary>
    public readonly record struct JumpCommand(double Heading, bool Shift, double Milliseconds);

    /// <summary>
    /// Reads "/vt jump &lt;heading&gt; [shift true|false] [milliseconds]" (also "/vt jumps": shift held,
    /// as in VirindiTank's command letters). False for any other line.
    /// </summary>
    public static bool TryParseJump(string text, out JumpCommand jump)
    {
        jump = default;
        var words = Words(text);
        if (words.Length < 3 || !IsVt(words[0]) || !words[1].StartsWith("jump", StringComparison.OrdinalIgnoreCase)) return false;
        bool shift = words[1].Length > 4 && words[1][4..].Contains('s', StringComparison.OrdinalIgnoreCase);
        if (!double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double heading)) return false;
        double ms = 1000;
        int at = 3;
        if (at < words.Length && bool.TryParse(words[at], out bool s)) { shift = s; at++; }
        if (at < words.Length && double.TryParse(words[at], NumberStyles.Float, CultureInfo.InvariantCulture, out double m)) ms = m;
        jump = new JumpCommand(heading, shift, ms);
        return true;
    }

    /// <summary>
    /// Does <paramref name="text"/> if it is one of the commands above (except "/vt jump", which
    /// navigation does as a jump waypoint). True when it was one; <paramref name="log"/> says what happened.
    /// </summary>
    public static bool TryRun(BotContext ctx, string text, Action<string> log)
    {
        var words = Words(text);
        if (words.Length < 2) return false;
        string plugin = words[0].ToLowerInvariant(), verb = words[1].ToLowerInvariant();
        if ((plugin is "/ub" or "/mt") && verb is "use" or "usei" or "usel")
        {
            string rest = string.Join(' ', words.Skip(2));
            Use(ctx, rest, inventory: verb != "usel", ground: verb != "usei", log);
            return true;
        }
        if (!IsVt(plugin)) return false;
        switch (verb)
        {
            case "nav" when words.Length >= 4 && words[2].Equals("load", StringComparison.OrdinalIgnoreCase):
                if (ctx.TryModule<NavModule>() is { } nav) log(nav.LoadVTankFile(string.Join(' ', words.Skip(3)), enable: true).Message);
                return true;
            case "stop":
                ctx.Engine.Stop();
                log("Macro stopped (/vt stop)");
                return true;
            case "start":
                ctx.Engine.Start();
                log("Macro started (/vt start)");
                return true;
        }
        return false;
    }

    /// <summary>"/ub use A" or "/ub use A on B": in the pack first, then the nearest on the ground.</summary>
    private static void Use(BotContext ctx, string rest, bool inventory, bool ground, Action<string> log)
    {
        string first = rest, second = "";
        int on = rest.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
        if (on > 0) { first = rest[..on]; second = rest[(on + 4)..]; }
        var a = Find(ctx.Host, first.Trim(), inventory, ground);
        if (a is null) { log($"Nothing named \"{first.Trim()}\" to use"); return; }
        if (second.Length > 0)
        {
            var b = Find(ctx.Host, second.Trim(), inventory: true, ground: true);
            if (b is null) { log($"Nothing named \"{second.Trim()}\" to use {a.Name} on"); return; }
            ctx.Host.UseWithTarget(a.Guid, b.Guid);
            log($"Using {a.Name} on {b.Name}");
            return;
        }
        ctx.Host.Use(a.Guid);
        log("Using " + a.Name);
    }

    /// <summary>An object by name (exact, else starting with it, ignoring case): carried first, then the nearest in the world.</summary>
    public static WorldObject? Find(IBotHost host, string name, bool inventory, bool ground)
    {
        if (name.Length == 0) return null;
        var me = host.NavPosition;
        WorldObject? best = null;
        int bestScore = int.MaxValue;
        float bestDistance = float.MaxValue;
        foreach (var o in host.Objects)
        {
            if (o.Guid == host.PlayerGuid) continue;
            int match = o.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? 0
                : o.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
            if (match < 0) continue;
            int score;
            float distance = 0;
            if (o.IsInWorld)
            {
                if (!ground) continue;
                distance = me is { } p && o.Position is { } op ? NavGeometry.Distance2D(p, op) : UseRange;
                if (distance > UseRange) continue;
                score = 2 + match;
            }
            else
            {
                if (!inventory) continue;
                score = match;
            }
            if (score < bestScore || (score == bestScore && distance < bestDistance)) { best = o; bestScore = score; bestDistance = distance; }
        }
        return best;
    }

    private static bool IsVt(string word) => word.Equals("/vt", StringComparison.OrdinalIgnoreCase) || word.Equals("/vtank", StringComparison.OrdinalIgnoreCase);

    private static string[] Words(string text) => text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
