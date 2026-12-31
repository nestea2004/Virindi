using AcClient.Core.Messages;

namespace AcClient.Core.World.Character;

/// <summary>A character option by the number Set Single Character Option takes. Numbers as ACE has them.</summary>
public enum CharacterOption : uint
{
    AutoRepeatAttacks = 0x00,
    IgnoreAllegianceRequests = 0x01,
    IgnoreFellowshipRequests = 0x02,
    IgnoreTradeRequests = 0x03,
    LetOthersGiveYouItems = 0x06,
    AttemptToDeceive = 0x09,
    AutoTarget = 0x0D,
    ShareFellowshipExperience = 0x0F,
    AcceptCorpseLooting = 0x10,
    ShareFellowshipLoot = 0x11,
    AutoAcceptFellowship = 0x12,
    HideHouseBarriers = 0x16,
    ShowAllegianceLogons = 0x18,
    UseChargeAttack = 0x19,
    AskBeforeCrafting = 0x1A,
    ListenToAllegianceChat = 0x1B,
    ShowDateOfBirth = 0x1C,
    ShowAge = 0x1D,
    ShowChessRank = 0x1E,
    ShowFishingSkill = 0x1F,
    ShowDeaths = 0x20,
    ListenToGeneralChat = 0x23,
    ListenToTradeChat = 0x24,
    ListenToLfgChat = 0x25,
    ListenToRoleplayChat = 0x26,
    AppearOffline = 0x27,
    ShowNumberOfTitles = 0x28,
    LeadMissileTargets = 0x2A,
    UseFastMissiles = 0x2B,
    ConfirmRareGems = 0x2D,
    ListenToSocietyChat = 0x2E,
    ShowHelm = 0x2F,
    ShowCloak = 0x32,
}

/// <summary>
/// Character options the server keeps with the character. The PlayerDescription carries them as
/// two words of flags (CharacterOptions1 and 2); one is changed with Set Single Character Option
/// (game action 0x0005: the option's number, then 1 or 0).
/// </summary>
public static class CharacterOptions
{
    public const uint SetSingleAction = 0x0005;

    /// <summary>Which word an option's flag is in, and the flag.</summary>
    private static readonly Dictionary<CharacterOption, (int Word, uint Flag)> Flags = new()
    {
        [CharacterOption.AutoRepeatAttacks] = (1, 0x2),
        [CharacterOption.IgnoreAllegianceRequests] = (1, 0x4),
        [CharacterOption.IgnoreFellowshipRequests] = (1, 0x8),
        [CharacterOption.LetOthersGiveYouItems] = (1, 0x40),
        [CharacterOption.AttemptToDeceive] = (1, 0x200),
        [CharacterOption.AutoTarget] = (1, 0x2000),
        [CharacterOption.IgnoreTradeRequests] = (1, 0x20000),
        [CharacterOption.ShareFellowshipExperience] = (1, 0x40000),
        [CharacterOption.AcceptCorpseLooting] = (1, 0x80000),
        [CharacterOption.ShareFellowshipLoot] = (1, 0x100000),
        [CharacterOption.HideHouseBarriers] = (1, 0x02000000),
        [CharacterOption.ListenToAllegianceChat] = (1, 0x40000000),
        [CharacterOption.ShowAllegianceLogons] = (1, 0x08000000),
        [CharacterOption.UseChargeAttack] = (1, 0x10000000),
        [CharacterOption.AutoAcceptFellowship] = (1, 0x20000000),
        [CharacterOption.AskBeforeCrafting] = (1, 0x80000000),
        [CharacterOption.ShowDateOfBirth] = (2, 0x2),
        [CharacterOption.ShowChessRank] = (2, 0x4),
        [CharacterOption.ShowFishingSkill] = (2, 0x8),
        [CharacterOption.ShowDeaths] = (2, 0x10),
        [CharacterOption.ShowAge] = (2, 0x20),
        [CharacterOption.ListenToGeneralChat] = (2, 0x100),
        [CharacterOption.ListenToTradeChat] = (2, 0x200),
        [CharacterOption.ListenToLfgChat] = (2, 0x400),
        [CharacterOption.ListenToRoleplayChat] = (2, 0x800),
        [CharacterOption.ListenToSocietyChat] = (2, 0x80000),
        [CharacterOption.AppearOffline] = (2, 0x1000),
        [CharacterOption.ShowNumberOfTitles] = (2, 0x2000),
        [CharacterOption.LeadMissileTargets] = (2, 0x8000),
        [CharacterOption.UseFastMissiles] = (2, 0x10000),
        [CharacterOption.ConfirmRareGems] = (2, 0x40000),
        [CharacterOption.ShowHelm] = (2, 0x100000),
        [CharacterOption.ShowCloak] = (2, 0x800000),
    };

    /// <summary>The "listen" option that decides whether the server sends a chat room's lines; null for a room without one.</summary>
    public static CharacterOption? ListenOption(string channel) => channel switch
    {
        "Allegiance" => CharacterOption.ListenToAllegianceChat,
        "General" => CharacterOption.ListenToGeneralChat,
        "Trade" => CharacterOption.ListenToTradeChat,
        "LFG" => CharacterOption.ListenToLfgChat,
        "Roleplay" => CharacterOption.ListenToRoleplayChat,
        "Society" => CharacterOption.ListenToSocietyChat,
        _ => null,
    };

    /// <summary>Whether an option is on in the two words; null when its word never came.</summary>
    public static bool? Read(CharacterOption option, uint? word1, uint? word2)
    {
        var (word, flag) = Flags[option];
        return (word == 1 ? word1 : word2) is uint o ? (o & flag) != 0 : null;
    }

    /// <summary>The two words with one option turned on or off; a word that never came stays unknown.</summary>
    public static (uint? Word1, uint? Word2) With(CharacterOption option, bool on, uint? word1, uint? word2)
    {
        var (word, flag) = Flags[option];
        uint? Change(uint? o) => on ? o | flag : o & ~flag;
        return word == 1 ? (Change(word1), word2) : (word1, Change(word2));
    }

    public static GameMessage SetSingle(uint sequence, CharacterOption option, bool on) =>
        ClientMessages.GameAction(sequence, (GameActionType)SetSingleAction, w => w.Write((uint)option).Write(on ? 1u : 0u));
}
