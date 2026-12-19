using System.Text.RegularExpressions;
using AcClient.Core.Messages;

namespace AcClient.Core.World.Combat;

/// <summary>Where a floating combat number rises: over your target, over your own character, or mid-screen.</summary>
public enum CombatTextSide { Target, Self, Centre }

/// <summary>What a floating combat number means, which decides its colour.</summary>
public enum CombatTextStyle
{
    /// <summary>Damage you dealt (white; spells in their element's colour).</summary>
    Damage,
    /// <summary>Damage you took (red).</summary>
    DamageTaken,
    /// <summary>Health you regained (green).</summary>
    Heal,
    /// <summary>An evade or a resist (grey-white words).</summary>
    Miss,
    /// <summary>Experience earned (purple, mid-screen).</summary>
    Experience,
    /// <summary>Something you were given (mid-screen).</summary>
    Loot,
}

/// <summary>
/// One floating combat text: the words, their meaning, where they rise, whether they are a crit,
/// and the other party's name (<see cref="Other"/>; the creature to float target-side text over).
/// </summary>
public sealed record CombatTextEvent(string Text, CombatTextStyle Style, CombatTextSide Side, bool Critical = false,
    DamageType DamageType = DamageType.None, string? Other = null);

/// <summary>
/// Turns what the client hears about combat (combat notices, magic chat lines, vital and
/// experience changes) into WoW-style floating combat text. Pure logic; any thread.
/// </summary>
public static class CombatText
{
    /// <summary>The text for a melee/missile notice; null for deaths and kills (those are alerts and chat).</summary>
    public static CombatTextEvent? From(CombatNotice notice) => notice.Kind switch
    {
        CombatNoticeKind.YouHit => new(notice.Damage.ToString(), CombatTextStyle.Damage, CombatTextSide.Target, notice.Critical, notice.DamageType, notice.Name),
        CombatNoticeKind.YouWereHit => new("-" + notice.Damage, CombatTextStyle.DamageTaken, CombatTextSide.Self, notice.Critical, notice.DamageType),
        CombatNoticeKind.TheyEvaded => new("Evade", CombatTextStyle.Miss, CombatTextSide.Target, Other: notice.Name),
        CombatNoticeKind.YouEvaded => new("Evade", CombatTextStyle.Miss, CombatTextSide.Self),
        _ => null,
    };

    // ACE's war and life magic lines ("Critical hit! You scorch the drudge for 42 points with Flame Bolt I.").
    private static readonly Regex SpellHitOut = new(
        @"^(?<crit>Critical hit! )?(?:Sneak attack! )?You \w+ (?<who>.+?) for (?<n>\d+) points? (?:of (?<what>\w+) )?with ",
        RegexOptions.Compiled);
    private static readonly Regex SpellHitIn = new(
        @"^(?<crit>Critical hit! )?(?:Sneak attack! )?(?<who>.+?) \w+ you for (?<n>\d+) points? (?:of (?<what>\w+) )?with ",
        RegexOptions.Compiled);
    private static readonly Regex ResistOut = new(@"^(?<who>.+?) resists your spell", RegexOptions.Compiled);
    private static readonly Regex ResistIn = new(@"^You resist the spell cast by ", RegexOptions.Compiled);
    private static readonly Regex Given = new(@"^(?<who>.+?) gives you (?<what>.+?)\.?$", RegexOptions.Compiled);

    /// <summary>
    /// Floating text for a chat line the server words itself: spell damage dealt or taken,
    /// resists, and gifts. Null for anything else (including the client's own combat lines,
    /// which come from <see cref="CombatNotice"/>s instead).
    /// </summary>
    public static CombatTextEvent? FromChat(ChatLine line)
    {
        if (line.Type is ChatMessageType.Speech or ChatMessageType.Tell or ChatMessageType.OutgoingTell
            or ChatMessageType.Channel or ChatMessageType.ChannelSend or ChatMessageType.Emote or ChatMessageType.Social
            or ChatMessageType.SocialSend or ChatMessageType.Allegiance or ChatMessageType.Fellowship || line.Sender != "")
            return null;
        string text = line.Text;
        if (SpellHitOut.Match(text) is { Success: true } o && uint.TryParse(o.Groups["n"].Value, out uint dealt))
            return new(dealt.ToString(), CombatTextStyle.Damage, CombatTextSide.Target, o.Groups["crit"].Success, Element(o.Groups["what"].Value), o.Groups["who"].Value);
        if (SpellHitIn.Match(text) is { Success: true } i && uint.TryParse(i.Groups["n"].Value, out uint taken))
            return new("-" + taken, CombatTextStyle.DamageTaken, CombatTextSide.Self, i.Groups["crit"].Success, Element(i.Groups["what"].Value));
        if (ResistOut.Match(text) is { Success: true } r) return new("Resist", CombatTextStyle.Miss, CombatTextSide.Target, Other: r.Groups["who"].Value);
        if (ResistIn.IsMatch(text)) return new("Resist", CombatTextStyle.Miss, CombatTextSide.Self);
        if (Given.Match(text) is { Success: true } g && line.Type is ChatMessageType.System or ChatMessageType.Broadcast)
            return new("+ " + g.Groups["what"].Value, CombatTextStyle.Loot, CombatTextSide.Centre);
        return null;
    }

    private static DamageType Element(string word) => word.ToLowerInvariant() switch
    {
        "fire" => DamageType.Fire,
        "cold" => DamageType.Cold,
        "acid" => DamageType.Acid,
        "lightning" or "electric" => DamageType.Electric,
        "nether" => DamageType.Nether,
        "slashing" => DamageType.Slash,
        "piercing" => DamageType.Pierce,
        "bludgeoning" => DamageType.Bludgeon,
        _ => DamageType.None,
    };

    /// <summary>
    /// A heal worth showing between two readings of your health, or null. Natural regeneration
    /// (a few points a tick) is skipped: the gain must be at least 6 points and 5% of the
    /// maximum, and the maximum must not have changed (a buff or level-up raising both is not a heal).
    /// </summary>
    public static CombatTextEvent? Heal(Vital before, Vital after)
    {
        if (before.Max == 0 || after.Max != before.Max || after.Current <= before.Current) return null;
        uint gained = after.Current - before.Current;
        if (gained < 6 || gained < after.Max * 0.05) return null;
        return new("+" + gained, CombatTextStyle.Heal, CombatTextSide.Self);
    }

    /// <summary>Experience earned since the last reading, or null when none (or the first reading).</summary>
    public static CombatTextEvent? Experience(long before, long after) =>
        before > 0 && after > before ? new($"+{after - before:N0} XP", CombatTextStyle.Experience, CombatTextSide.Centre) : null;
}

/// <summary>How an on-screen alert is coloured: red errors, yellow notices.</summary>
public enum AlertSeverity { Error, Notice }

/// <summary>
/// Decides which chat lines also flash at the top-centre of the screen, WoW-style: the server's
/// WeenieErrors ("You're too busy!", "Your target is out of range!") in red, and a few important
/// notices (level-ups, world broadcasts, your death) in yellow. Pure logic; any thread.
/// </summary>
public static class Alerts
{
    // Every message WeenieErrors knows, except the ones that are notices.
    private static readonly HashSet<string> KnownErrors = BuildKnownErrors();

    private static HashSet<string> BuildKnownErrors()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (uint code = 1; code < 0x1000; code++)
            if (Interaction.WeenieErrors.Describe(code) is { } text && !text.StartsWith("(error", StringComparison.Ordinal))
                set.Add(text);
        foreach (uint notice in Interaction.WeenieErrors.Notices)
            set.Remove(Interaction.WeenieErrors.Describe(notice)!);
        return set;
    }

    // Errors the server or this client words itself.
    private static readonly string[] ErrorPrefixes =
    {
        "You can't ", "You cannot ", "You don't have enough ", "You are too ", "You're too ",
        "There are no enemies nearby", "You fail to affect ", "Your target is ", "You must be ",
        "You are not ", "Unable to ",
    };

    /// <summary>The alert for a chat line, or null when it belongs in chat only.</summary>
    public static AlertSeverity? Classify(ChatLine line)
    {
        string text = line.Text;
        if (text.Length == 0 || line.Sender != "") return null;
        switch (line.Type)
        {
            case ChatMessageType.System:
            case ChatMessageType.Magic:
            case ChatMessageType.Spellcasting:
            case ChatMessageType.Combat:
                if (KnownErrors.Contains(text) || text.Contains("(error 0x", StringComparison.Ordinal)) return AlertSeverity.Error;
                foreach (var prefix in ErrorPrefixes)
                    if (text.StartsWith(prefix, StringComparison.Ordinal)) return AlertSeverity.Error;
                return null;
            case ChatMessageType.Advancement:
                return text.StartsWith("You are now level", StringComparison.Ordinal)
                    || text.StartsWith("Congratulations", StringComparison.Ordinal) ? AlertSeverity.Notice : null;
            case ChatMessageType.WorldBroadcast:
                return AlertSeverity.Notice;
            default:
                return null;
        }
    }
}

/// <summary>
/// The lines in the alert frame: newest first, at most <see cref="MaxLines"/>, each shown for
/// <see cref="Lifetime"/> seconds. A repeat of a line still showing doesn't add a line: it moves
/// to the top, restarts its time and counts up ("You're too busy! (x3)"). Times are seconds on
/// any steady clock. Not thread-safe (the HUD uses it on the main thread).
/// </summary>
public sealed class AlertLog
{
    public const int MaxLines = 3;
    public const double Lifetime = 4.0;

    public sealed class Entry(string text, AlertSeverity severity, double shownAt)
    {
        public string Text { get; } = text;
        public AlertSeverity Severity { get; } = severity;
        public double ShownAt { get; internal set; } = shownAt;
        public int Count { get; internal set; } = 1;

        /// <summary>The text with its repeat count ("... (x2)").</summary>
        public string Display => Count > 1 ? $"{Text} (x{Count})" : Text;

        /// <summary>1 while fresh, fading to 0 over the last second of its life.</summary>
        public float Opacity(double now) => (float)Math.Clamp(ShownAt + Lifetime - now, 0, 1);
    }

    private readonly List<Entry> _entries = new();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Entry> Entries => _entries;

    public void Push(string text, AlertSeverity severity, double now)
    {
        Expire(now);
        int existing = _entries.FindIndex(e => e.Text == text && e.Severity == severity);
        if (existing >= 0)
        {
            var e = _entries[existing];
            _entries.RemoveAt(existing);
            e.Count++;
            e.ShownAt = now;
            _entries.Insert(0, e);
            return;
        }
        _entries.Insert(0, new Entry(text, severity, now));
        if (_entries.Count > MaxLines) _entries.RemoveRange(MaxLines, _entries.Count - MaxLines);
    }

    /// <summary>Drops lines whose time is up; true if any went.</summary>
    public bool Expire(double now) => _entries.RemoveAll(e => now - e.ShownAt >= Lifetime) > 0;
}

/// <summary>
/// Notices when the player walks into a named place (a town from <see cref="Map.Towns"/>), for a
/// WoW-style banner. Leaving needs 150 m more than arriving, so walking along the edge doesn't
/// flicker. Not thread-safe.
/// </summary>
public sealed class PlaceTracker
{
    public const float EnterMetres = 600f, LeaveMetres = 750f;

    /// <summary>The place you are in, or null in the wilds.</summary>
    public Map.Town? Current { get; private set; }

    /// <summary>Feeds a global position; returns the town just entered, else null.</summary>
    public Map.Town? Update(float x, float y)
    {
        if (Current is { } here && System.Numerics.Vector2.Distance(here.Global, new(x, y)) <= LeaveMetres)
        {
            // Still here, unless another town is now nearer and inside its own radius.
            var nearer = Map.Towns.Near(x, y, EnterMetres);
            if (nearer is null || nearer == here
                || System.Numerics.Vector2.Distance(nearer.Global, new(x, y)) >= System.Numerics.Vector2.Distance(here.Global, new(x, y)))
                return null;
            Current = nearer;
            return nearer;
        }
        Current = Map.Towns.Near(x, y, EnterMetres);
        return Current;
    }
}
