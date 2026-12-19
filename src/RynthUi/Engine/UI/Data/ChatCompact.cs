// ============================================================================
//  RynthCore.Engine - UI/Data/ChatCompact.cs
//  "Compact combat lines" (2026-12-11, players on Discord 2026-12-09/10: "any way
//  to shorten and minimize chat output from combat", "could be color coded based
//  on elements"). The game's damage lines, shortened for the chat window only:
//
//    You eradicate Ancient Sandshark for 5579 points with Incantation of Nether Bolt.
//      -> "→ Ancient Sandshark 5579 (Nether Bolt)"
//    Mosswart Worshipper bashes you for 38 points of fire damage!
//      -> "← Mosswart Worshipper 38 fire"
//
//  with the number and the element (or the spell) coloured by element. A display
//  transform: ChatLine.Text keeps the line as AC printed it, the rules match that,
//  and plugins and metas get the game's line from their own hooks, never this.
//  Pure (no ImGui, no engine state), so tools/ChatCompactTests runs it as is.
// ============================================================================

using System;
using System.Text;
using System.Text.RegularExpressions;

namespace RynthCore.Engine.UI.Data;

/// <summary>A compact line and its colour runs (offsets into <see cref="Text"/>).</summary>
internal sealed record ChatCompactLine(string Text, ChatSpan[] Spans);

internal static class ChatCompact
{
    public const string Out = "→", In = "←";

    // "You <verb> <target> for <n> point(s) of <type> damage!" / "... for <n> points with <spell>."
    private static readonly Regex OutHit = new(
        @"^(?<crit>Critical hit!\s*)?You (?<verb>[a-z]+) (?<who>.+?) for (?<n>\d[\d,]*) points? (?:of (?<type>[a-z]+) damage|with (?<spell>[^.!]+))[.!]?(?<rest>\s+\S.*)?$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(15));

    // "<who> <verb> you[r <part>] for <n> point(s) of <type> damage!" / "... with <spell>."
    private static readonly Regex InHit = new(
        @"^(?<crit>Critical hit!\s*)?(?<who>.+?) (?<verb>[a-z]+) you(?:r (?<part>[a-z ]+?))? for (?<n>\d[\d,]*) points? (?:of (?<type>[a-z]+) damage|with (?<spell>[^.!]+))[.!]?(?<rest>\s+\S.*)?$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(15));

    /// <summary>The verbs of lines that aren't a hit (heals, drains, transfers): left as they are.</summary>
    private static bool NotAHit(string verb) => verb is "heal" or "heals" or "drain" or "drains" or "restore" or "restores"
        or "transfer" or "transfers" or "give" or "gives" or "boost" or "boosts";

    /// <summary>AC's combat chat types (the Combat tab, ChatRetailVerdict.ChannelForType); -1 is an old RynthChat.</summary>
    public static bool IsCombatType(int chatType) => chatType is -1 or 0x06 or 0x07 or 0x11 or 0x15 or 0x16;

    /// <summary>The compact form of a damage line, or null for any other line (shown as it is).</summary>
    public static ChatCompactLine? Format(string? text, int chatType)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 300 || !IsCombatType(chatType)) return null;
        if (text.IndexOf(" for ", StringComparison.Ordinal) < 0 || text.IndexOf(" point", StringComparison.Ordinal) < 0) return null;
        try
        {
            Match m = OutHit.Match(text);
            bool outgoing = m.Success;
            if (outgoing)
            {
                string target = m.Groups["who"].Value;
                if (target is "yourself" or "you") return null;
            }
            else
            {
                m = InHit.Match(text);
                if (!m.Success) return null;
                string who = m.Groups["who"].Value;
                if (who.StartsWith("You ", StringComparison.Ordinal) || who == "You") return null;
            }
            if (NotAHit(m.Groups["verb"].Value)) return null;
            return Build(outgoing, m);
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private static ChatCompactLine Build(bool outgoing, Match m)
    {
        string who = m.Groups["who"].Value;
        if (who.StartsWith("the ", StringComparison.Ordinal)) who = who[4..];
        string n = m.Groups["n"].Value;
        string type = m.Groups["type"].Value;
        string spell = m.Groups["spell"].Value;
        Element el = type.Length > 0 ? ElementOfDamage(type) : ElementOfSpell(spell);
        uint argb = ElementArgb(el);

        var sb = new StringBuilder(64);
        var spans = new System.Collections.Generic.List<ChatSpan>(3);
        sb.Append(outgoing ? Out : In).Append(' ').Append(who).Append(' ');
        int numAt = sb.Length;
        sb.Append(n);
        if (type.Length > 0)
        {
            sb.Append(' ').Append(ElementWord(el, type));
            spans.Add(new ChatSpan(numAt, sb.Length - numAt, argb));
        }
        else
        {
            if (argb != 0) spans.Add(new ChatSpan(numAt, n.Length, argb));
            sb.Append(" (");
            int spellAt = sb.Length;
            sb.Append(ShortSpell(spell));
            if (argb != 0) spans.Add(new ChatSpan(spellAt, sb.Length - spellAt, argb));
            sb.Append(')');
        }
        if (m.Groups["crit"].Success)
        {
            sb.Append(" crit");
            spans.Add(new ChatSpan(sb.Length - 4, 4, CritArgb));
        }
        string rest = m.Groups["rest"].Value.Trim();
        if (rest.Length > 0) sb.Append(' ').Append(rest);
        // Spans with no colour of their own (physical damage) are left out: the line's colour.
        spans.RemoveAll(s => s.Argb == 0);
        return new ChatCompactLine(sb.ToString(), spans.ToArray());
    }

    /// <summary>"Incantation of Nether Bolt" -> "Nether Bolt"; other names as they are.</summary>
    public static string ShortSpell(string spell)
    {
        const string Inc = "Incantation of ";
        return spell.StartsWith(Inc, StringComparison.OrdinalIgnoreCase) ? spell[Inc.Length..] : spell;
    }

    // ── Elements ─────────────────────────────────────────────────────────

    public enum Element { None, Slash, Pierce, Bludgeon, Fire, Cold, Acid, Lightning, Nether, Health }

    public const uint CritArgb = 0xFFFFD24A;

    /// <summary>The colour of an element's damage (0xAARRGGBB); 0 for physical damage (the line's colour).</summary>
    public static uint ElementArgb(Element el) => el switch
    {
        Element.Fire => 0xFFFF7A33,
        Element.Cold => 0xFF66CCFF,
        Element.Acid => 0xFF8FE04A,
        Element.Lightning => 0xFFB48CFF,
        Element.Nether => 0xFF5FD6A8,
        Element.Health => 0xFFFF5A5A,
        _ => 0u,
    };

    public static Element ElementOfDamage(string type) => type.ToLowerInvariant() switch
    {
        "slashing" or "slash" => Element.Slash,
        "piercing" or "pierce" => Element.Pierce,
        "bludgeoning" or "bludgeon" => Element.Bludgeon,
        "fire" or "flame" => Element.Fire,
        "cold" or "frost" => Element.Cold,
        "acid" => Element.Acid,
        "electric" or "electrical" or "lightning" => Element.Lightning,
        "nether" or "void" => Element.Nether,
        "health" => Element.Health,
        _ => Element.None,
    };

    /// <summary>A war or void spell's element from its name (Flame Bolt, Frost Volley, Nether Streak, ...).</summary>
    public static Element ElementOfSpell(string spell)
    {
        string s = spell.ToLowerInvariant();
        if (s.Contains("nether") || s.Contains("corrosion") || s.Contains("corruption") || s.Contains("void")) return Element.Nether;
        if (s.Contains("flame") || s.Contains("fire") || s.Contains("inferno") || s.Contains("blaze")) return Element.Fire;
        if (s.Contains("frost") || s.Contains("ice") || s.Contains("cold") || s.Contains("blizzard")) return Element.Cold;
        if (s.Contains("acid")) return Element.Acid;
        if (s.Contains("lightning") || s.Contains("electric") || s.Contains("spark")) return Element.Lightning;
        if (s.Contains("shock wave") || s.Contains("shockwave")) return Element.Bludgeon;
        if (s.Contains("blade")) return Element.Slash;
        if (s.Contains("force")) return Element.Pierce;
        if (s.Contains("drain") || s.Contains("harm")) return Element.Health;
        return Element.None;
    }

    /// <summary>The word shown for a damage type: short for the physical ones, "lightning" for electric.</summary>
    private static string ElementWord(Element el, string type) => el switch
    {
        Element.Slash => "slash",
        Element.Pierce => "pierce",
        Element.Bludgeon => "blunt",
        Element.Lightning => "lightning",
        _ => type.ToLowerInvariant(),
    };
}

/// <summary>
/// What the chat window shows for a line (ChatView): the line as AC printed it, or its compact form
/// while "Compact combat lines" is on, and after either the "×N" of a folded repeat (ChatRepeats).
/// Worked out once per line and kept on it (the pump sets Repeat before the line is published).
/// </summary>
internal static class ChatDisplay
{
    private sealed class Entry
    {
        public ChatCompactLine? Compact;
        public string Plain = "";
        public string? CompactText;
    }

    private static Entry Of(ChatLine line)
    {
        if (line.DisplayCache is Entry e) return e;
        string suffix = ChatRepeats.Suffix(line.Repeat);
        ChatCompactLine? compact = ChatCompact.Format(line.Text, line.ChatType);
        e = new Entry
        {
            Compact = compact,
            Plain = suffix.Length == 0 ? line.Text : line.Text + suffix,
            CompactText = compact == null ? null : compact.Text + suffix,
        };
        line.DisplayCache = e;
        return e;
    }

    /// <summary>The line's compact form, or null when it has none (worked out on the first call).</summary>
    public static ChatCompactLine? CompactOf(ChatLine line) => Of(line).Compact;

    /// <summary>The text shown for <paramref name="line"/>.</summary>
    public static string Text(ChatLine line, bool compact)
    {
        Entry e = Of(line);
        return compact && e.CompactText != null ? e.CompactText : e.Plain;
    }

    /// <summary>
    /// The colour runs of the shown text: the compact form's (while it is shown) or
    /// <paramref name="plainSpans"/> (the rules' and the plugin's, offsets into the game's text,
    /// which the shown text starts with), then the count of a folded repeat.
    /// </summary>
    public static ChatSpan[]? Spans(ChatLine line, bool compact, ChatSpan[]? plainSpans)
    {
        Entry e = Of(line);
        ChatSpan[]? spans = compact && e.Compact != null ? (e.Compact.Spans.Length > 0 ? e.Compact.Spans : null) : plainSpans;
        if (line.Repeat <= 1) return spans;
        string shown = compact && e.CompactText != null ? e.CompactText : e.Plain;
        int len = ChatRepeats.Suffix(line.Repeat).Length;
        var count = new ChatSpan(shown.Length - len, len, ChatRepeats.CountArgb);
        if (spans == null || spans.Length == 0) return new[] { count };
        var all = new ChatSpan[spans.Length + 1];
        Array.Copy(spans, all, spans.Length);
        all[^1] = count;
        return all;
    }
}
