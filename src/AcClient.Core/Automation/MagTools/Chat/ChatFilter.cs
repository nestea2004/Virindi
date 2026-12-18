using System.Text.RegularExpressions;
using AcClient.Core.Messages;

namespace AcClient.Core.Automation.MagTools.Chat;

/// <summary>
/// Which lines the chat filter hides from the chat window (after Mag-Tools by Mag-nus, whose
/// filter page offers the same list). The lines still reach everything else: the logger, the
/// macro, alerts and floating combat text.
/// </summary>
public sealed class ChatFilterSettings
{
    public bool Enabled { get; set; } = true;

    // Combat
    public bool AttackEvades { get; set; }
    public bool DefenseEvades { get; set; }
    public bool AttackResists { get; set; }
    public bool DefenseResists { get; set; }
    public bool NonPkFails { get; set; }
    public bool DirtyFighting { get; set; }
    public bool MonsterDeaths { get; set; }

    // Magic
    public bool MySpellWords { get; set; }
    public bool OthersSpellWords { get; set; }
    public bool Fizzles { get; set; }
    public bool ComponentsUsed { get; set; }
    public bool SpellsExpiring { get; set; }

    // Crafting and items
    public bool HealingKitSuccess { get; set; }
    public bool HealingKitFail { get; set; }
    public bool Salvaging { get; set; }
    public bool SalvagingFails { get; set; }
    public bool CraftsmanAura { get; set; }
    public bool ManaStones { get; set; }

    // People and NPCs
    public bool TradeBuffBotSpam { get; set; }
    public bool FailedAssess { get; set; }
    public bool KillTaskComplete { get; set; }
    public bool VendorTells { get; set; }
    public bool MonsterTells { get; set; }
    public bool NpcChatter { get; set; }
    public bool OthersEmotes { get; set; }
    public bool ArbitratorSpam { get; set; }
    public bool AllArbitrator { get; set; }

    // Notices
    public bool TooBusy { get; set; }

    /// <summary>Regular expressions (case ignored): any line they match is hidden.</summary>
    public List<string> Patterns { get; set; } = new();
}

/// <summary>Who said a line, as far as the filter cares.</summary>
public enum SpeakerKind { Unknown, Player, Vendor, Npc, Monster }

/// <summary>One option of the filter page: its label, its group, and the setting it reads and writes.</summary>
public sealed record ChatFilterOption(string Group, string Label, Func<ChatFilterSettings, bool> Get, Action<ChatFilterSettings, bool> Set);

/// <summary>The filter's tests. Pure: the caller says who the player is and what kind of thing a speaker is.</summary>
public static class ChatFilterRules
{
    public static readonly IReadOnlyList<ChatFilterOption> Options =
    [
        new("Combat", "Your attacks evaded", s => s.AttackEvades, (s, v) => s.AttackEvades = v),
        new("Combat", "Attacks you evade", s => s.DefenseEvades, (s, v) => s.DefenseEvades = v),
        new("Combat", "Your spells resisted", s => s.AttackResists, (s, v) => s.AttackResists = v),
        new("Combat", "Spells you resist", s => s.DefenseResists, (s, v) => s.DefenseResists = v),
        new("Combat", "Non-PK spell failures", s => s.NonPkFails, (s, v) => s.NonPkFails = v),
        new("Combat", "Dirty Fighting procs", s => s.DirtyFighting, (s, v) => s.DirtyFighting = v),
        new("Combat", "Monster deaths", s => s.MonsterDeaths, (s, v) => s.MonsterDeaths = v),
        new("Magic", "Your spell words", s => s.MySpellWords, (s, v) => s.MySpellWords = v),
        new("Magic", "Others' spell words", s => s.OthersSpellWords, (s, v) => s.OthersSpellWords = v),
        new("Magic", "Fizzles", s => s.Fizzles, (s, v) => s.Fizzles = v),
        new("Magic", "Components used", s => s.ComponentsUsed, (s, v) => s.ComponentsUsed = v),
        new("Magic", "Spells expiring", s => s.SpellsExpiring, (s, v) => s.SpellsExpiring = v),
        new("Items", "Healing kit success", s => s.HealingKitSuccess, (s, v) => s.HealingKitSuccess = v),
        new("Items", "Healing kit failure", s => s.HealingKitFail, (s, v) => s.HealingKitFail = v),
        new("Items", "Salvaging results", s => s.Salvaging, (s, v) => s.Salvaging = v),
        new("Items", "Salvaging failures", s => s.SalvagingFails, (s, v) => s.SalvagingFails = v),
        new("Items", "Craftsman aura", s => s.CraftsmanAura, (s, v) => s.CraftsmanAura = v),
        new("Items", "Mana stones", s => s.ManaStones, (s, v) => s.ManaStones = v),
        new("People", "Trade and buff bot spam", s => s.TradeBuffBotSpam, (s, v) => s.TradeBuffBotSpam = v),
        new("People", "Failed assess", s => s.FailedAssess, (s, v) => s.FailedAssess = v),
        new("People", "Kill task complete", s => s.KillTaskComplete, (s, v) => s.KillTaskComplete = v),
        new("People", "Vendor tells", s => s.VendorTells, (s, v) => s.VendorTells = v),
        new("People", "Monster tells", s => s.MonsterTells, (s, v) => s.MonsterTells = v),
        new("People", "NPC chatter", s => s.NpcChatter, (s, v) => s.NpcChatter = v),
        new("People", "Others' emotes", s => s.OthersEmotes, (s, v) => s.OthersEmotes = v),
        new("People", "Arbitrator spam", s => s.ArbitratorSpam, (s, v) => s.ArbitratorSpam = v),
        new("People", "All Arbitrator chat", s => s.AllArbitrator, (s, v) => s.AllArbitrator = v),
        new("Notices", "\"You're too busy!\"", s => s.TooBusy, (s, v) => s.TooBusy = v),
    ];

    private const string Arbitrator = "Master Arbitrator";

    // What retail says when you kill something: the victim's name around one of these.
    private static readonly string[] KillPhrases =
    [
        "You killed ", " body with the force of your assault", " to tiny pieces", "into tiny pieces", " is shattered by your assault",
        " to an untimely end", "You have killed ", " is incinerated by your assault", " is liquified", " is torn to ribbons",
        " is reduced to cinders", " is dessicated", "You smite ", "You obliterate ", "You beat ", "s last breath", "You flatten ",
        "You knock ", "You bring ", " was no match for you", "You run ", " is utterly destroyed", "Your killing blow",
        "seared corpse smolders", "You split ", "You cleave ", "You slay ", "You annihilate ", "You suffocate ", "You electrify ",
        "You freeze ", "You burn ", "You eradicate ", " corpse is dissolved",
    ];

    /// <summary>True when the line should not be shown in the chat window.</summary>
    public static bool Hides(ChatFilterSettings s, ChatLine line, string myName, uint? myGuid, Func<string, uint?, SpeakerKind> speaker)
    {
        if (!s.Enabled || string.IsNullOrEmpty(line.Text)) return false;
        string text = line.Text.Trim();
        bool spoken = IsSpoken(line);
        bool mine = IsMine(line, myName, myGuid);

        if (!spoken)
        {
            if (s.AttackEvades && text.EndsWith(" evaded your attack.")) return true;
            if (s.DefenseEvades && text.StartsWith("You evaded ")) return true;
            if (s.AttackResists && text.Contains(" resists your spell")) return true;
            if (s.DefenseResists && (text.StartsWith("You resist the spell cast by ")
                || (text.StartsWith("You have no appropriate target") && text.Contains("spell"))
                || text.StartsWith("You are an invalid target for the spell")
                || text.Contains("tried to cast a spell on you, but was too far away!"))) return true;
            if (s.NonPkFails && ((text.StartsWith("You fail to affect ") && text.Contains("you are not a player killer"))
                || (text.Contains("fails to affect you") && text.Contains("is not a player killer")))) return true;
            if (s.DirtyFighting && text.StartsWith("Dirty Fighting! ") && text.Contains(" delivers a")) return true;
            if (s.MonsterDeaths && line.Type is ChatMessageType.CombatSelf or ChatMessageType.Combat or ChatMessageType.Broadcast
                && KillPhrases.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase)) && !text.Contains(" damage")) return true;
            if (s.Fizzles && text.StartsWith("Your spell fizzled")) return true;
            if (s.ComponentsUsed && text.StartsWith("The spell consumed the following components")) return true;
            if (s.SpellsExpiring && (text.Contains("has expired.") || text.Contains("have expired."))
                && !text.Contains("Brilliance") && !text.Contains("Prodigal") && !text.Contains("Spectral")) return true;
            if (s.HealingKitSuccess && text.StartsWith("You ") && text.Contains(" heal yourself for ")) return true;
            if (s.HealingKitFail && text.StartsWith("You fail to heal yourself")) return true;
            if (s.Salvaging && text.StartsWith("You obtain ") && text.Contains(" using your knowledge of ")) return true;
            if (s.SalvagingFails && (text.StartsWith("Salvaging Failed!") || text.Contains("The following were not suitable for salvaging"))) return true;
            if (s.CraftsmanAura && text.StartsWith("Your Aura of the Craftsman augmentation") || s.CraftsmanAura && text.StartsWith("Your Aura of the Craftman augmentation")) return true;
            if (s.ManaStones && (text.StartsWith("The Mana Stone gives ") || text.StartsWith("The Mana Stone drains ")
                || (text.StartsWith("You need ") && text.EndsWith(" more mana to fully charge your items."))
                || (text.StartsWith("The ") && text.EndsWith(" is destroyed.")))) return true;
            if (s.FailedAssess && text.EndsWith("tried and failed to assess you!")) return true;
            if (s.KillTaskComplete && text.StartsWith("You have killed ") && text.EndsWith("Your task is complete!")) return true;
            if (s.TooBusy && text.StartsWith("You're too busy")) return true;
            if (s.TradeBuffBotSpam && line.Type == ChatMessageType.Emote && (text.EndsWith("-t-") || text.EndsWith("-b-"))) return true;
            if (s.AllArbitrator && text.StartsWith("Your fellowship is now locked.") && text.Contains("15 minutes to be recruited")) return true;
        }

        if (line.Type == ChatMessageType.Spellcasting)
        {
            if (mine ? s.MySpellWords : s.OthersSpellWords) return true;
        }
        if (s.OthersEmotes && !mine && line.Type is ChatMessageType.Emote or ChatMessageType.Social) return true;
        if (s.TradeBuffBotSpam && line.Type == ChatMessageType.Speech && (text.EndsWith("-t-") || text.EndsWith("-b-")
            || text.EndsWith("-t-\"") || text.EndsWith("-b-\""))) return true;

        if (line.Sender == Arbitrator && spoken)
        {
            if (s.AllArbitrator) return true;
            if (s.ArbitratorSpam && (text.StartsWith("You shall be known") || text.StartsWith("Take this knowledge") || text.StartsWith("Use the the key")
                || text.StartsWith("Use the key") || text.StartsWith("Your fellowship") || text.StartsWith("Use one of the") || text.StartsWith("Don't forget")))
                return true;
        }

        if (!mine && line.Sender.Length > 0 && (s.VendorTells || s.MonsterTells || s.NpcChatter))
        {
            var kind = speaker(line.Sender, line.SenderGuid);
            bool tell = line.Type is ChatMessageType.Tell;
            if (tell && s.VendorTells && kind == SpeakerKind.Vendor) return true;
            if (tell && s.MonsterTells && kind == SpeakerKind.Monster) return true;
            if (line.Type == ChatMessageType.Speech && s.NpcChatter && kind == SpeakerKind.Npc) return true;
        }

        foreach (var pattern in s.Patterns)
            if (Pattern(pattern) is { } rx && SafeMatch(rx, line.ToString())) return true;
        return false;
    }

    /// <summary>Speech, tells, channels and emotes: lines someone said, which the text rules never touch.</summary>
    public static bool IsSpoken(ChatLine line) => line.Type is ChatMessageType.Speech or ChatMessageType.Tell or ChatMessageType.OutgoingTell
        or ChatMessageType.Channel or ChatMessageType.ChannelSend or ChatMessageType.Fellowship or ChatMessageType.Allegiance
        or ChatMessageType.Spellcasting or ChatMessageType.AdminTell
        || (line.Sender.Length > 0 && line.Type is not ChatMessageType.Emote);

    public static bool IsMine(ChatLine line, string myName, uint? myGuid) =>
        (myGuid is { } g && line.SenderGuid == g) || line.Sender == "You" || (myName.Length > 0 && line.Sender == myName);

    private static bool SafeMatch(Regex rx, string text)
    {
        try { return rx.IsMatch(text); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    private static readonly Dictionary<string, Regex?> Compiled = new();

    /// <summary>A pattern compiled once; null when it isn't a valid regular expression.</summary>
    public static Regex? Pattern(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        lock (Compiled)
        {
            if (Compiled.TryGetValue(pattern, out var rx)) return rx;
            try { rx = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); }
            catch (ArgumentException) { rx = null; }
            return Compiled[pattern] = rx;
        }
    }
}
