namespace AcClient.Core.World.Interaction;

/// <summary>Readable text for the WeenieError codes a use can end with (UseDone, WeenieError events).</summary>
public static class WeenieErrors
{
    public const uint None = 0x0000;

    /// <summary>"_ can't be dropped": the item is attuned to its owner.</summary>
    public const uint AttunedItem = 0x0426;

    /// <summary>
    /// Why an item couldn't be worn or wielded, for the codes that say the character isn't up to it;
    /// null for others. <paramref name="needs"/> is what the item asks for ("Level 180"), if known.
    /// </summary>
    public static string? WieldRefusal(uint code, string item, IEnumerable<string> needs)
    {
        string? why = code switch
        {
            0x0420 => "your level is too low",
            0x0421 => "your level is too high",
            0x042E or 0x0468 => "your skill is too low",
            _ => null,
        };
        if (why is null) return null;
        string wants = string.Join(", ", needs);
        return $"You can't use {item}: {why}." + (wants.Length > 0 ? $" It needs {wants}." : "");
    }

    /// <summary>
    /// Codes that come without anything to tell the player: a craft that ended after the server said
    /// why, and a trade window that closed (ACE sends it after every trade, completed or not).
    /// </summary>
    public static bool IsSilent(uint code) => code is 0x0436 or 0x0451;

    /// <summary>Codes that are news rather than something going wrong.</summary>
    public static readonly IReadOnlyList<uint> Notices = [0x051D, 0x0512, 0x0513];

    /// <summary>
    /// The message for a code that comes with a word to fill in (WeenieErrorWithString): Virindi's
    /// own wording for a few, the retail client's (<see cref="WeenieErrorText"/>) for the rest; null
    /// for codes the client has no sentence for, whose text is shown as it came.
    /// </summary>
    public static string? Describe(uint code, string word) => code switch
    {
        0x0488 => $"You must be above level {word} to purchase this dwelling.",
        0x0489 => $"You must be at or below level {word} to purchase this dwelling.",
        0x048B => $"You must be above allegiance rank {word} to purchase this dwelling.",
        0x048C => $"You must be at or below allegiance rank {word} to purchase this dwelling.",
        0x04E8 => $"The {word} cannot be used while on a hook, and only the owner may open the hook.",
        0x04E9 => $"The {word} cannot be used while on a hook. Show your hooks to make the hook openable.",
        0x04EA => $"The {word} can only be used while on a hook.",
        0x0510 => $"You can't hook any more {word} on your house.",
        0x0514 => $"You now have the maximum number of {word} hooked.",
        0x0515 => $"You may hook more {word} again.",
        _ => WeenieErrorText.Fill(code, word),
    };

    /// <summary>The message for a code, or null for <see cref="None"/>; unknown codes show their number.</summary>
    public static string? Describe(uint code) => code switch
    {
        None => null,
        0x001D => "You're too busy!",
        0x0036 => "Action cancelled!",
        0x0037 => "That is no longer there.",
        0x0038 => "There is nothing there.",
        0x0039 => "You can't get there from here.",
        0x003C => "You teleported, so that was cancelled.",
        AttunedItem => "It is attuned to you and can't be dropped or given away.",
        0x003E => "You are too tired to do that!",
        0x03EE => "The container is closed!",
        0x0400 => "You don't have all the components for this spell.",
        0x0401 => "You don't have enough Mana to cast this spell.",
        0x0402 => "Your spell fizzled.",
        0x0403 => "Your spell's target is missing!",
        0x0404 => "Your projectile spell mislaunched!",
        0x0406 => "Your target is out of range!",
        0x0407 => "Your spell cannot be cast outside.",
        0x0408 => "Your spell cannot be cast inside.",
        0x0409 => "Your spell failed.",
        0x040A => "You are unprepared to cast a spell.",
        0x0420 => "Your level is too low.",
        0x0421 => "Your level is too high.",
        0x042A => "You are already attacking.",
        0x042C => "You don't have a target.",
        // Crafting (tinkering, Aetheria, cooking): ACE often explains first, then ends the use with one of these.
        0x0435 => "Your craft attempt fails.",
        0x0437 => "Either you or one of the items involved does not pass the requirements for this craft interaction.",
        0x0438 => "You do not have all the necessary items.",
        0x0439 => "Not all the items are available.",
        0x043A => "You must be at rest in peace mode to do trade skills.",
        0x043B => "You are not trained in that trade skill.",
        0x043C => "Your hands must be free.",
        0x043D => "You cannot link to that portal!",
        0x043E => "You have solved this quest too recently!",
        0x043F => "You have solved this quest too many times!",
        // Trades: the retail client has no sentence for these, so the wording is Virindi's.
        0x044C => "That player isn't taking trade requests.",
        0x044D => "You can't trade with someone who is squelched.",
        0x044E => "You are too far away to trade.",
        0x044F => "One of you is already in a trade.",
        0x0450 => "You can't do that while trading.",
        0x0451 => "The trade was closed.",
        0x0452 => "The trade has expired.",
        0x0453 => "That item is being traded.",
        0x0454 => "Empty the container before you trade it.",
        0x0455 => "Both of you must be in peace mode to trade.",
        0x0456 => "The trade could not be completed.",
        0x0457 or 0x045B => "The trade has changed. Look it over and accept it again.",
        0x0458 => "You don't have a trade open.",
        0x0459 => "There is nothing in the trade.",
        0x045A => "You have already accepted the trade.",
        0x045E or 0x045F => "You do not own a house!",
        0x0460 => "You already own a house.",
        0x0461 => "The house could not be bought.",
        0x0462 => "The upkeep could not be paid.",
        0x0469 => "You have used all the hooks you are allowed to use for this house.",
        0x046B => "You don't own the house this hook belongs to.",
        0x047E => "You aren't in an allegiance.",
        0x047F => "You must own a house to use this command.",
        0x0480 or 0x0481 => "Your monarch does not own a mansion or a villa!",
        0x0482 => "Your monarch has closed the mansion to the Allegiance.",
        0x048A => "You must be a monarch to purchase this dwelling.",
        0x0498 => "You have moved too far!",
        0x04AF => "The lock is already unlocked.",
        0x04B0 => "You can't lock or unlock that!",
        0x04B1 => "You can't lock or unlock what is open!",
        0x04B2 => "The key doesn't fit this lock.",
        0x04B3 => "The lock has been used too recently.",
        0x04B4 => "You aren't trained in lockpicking!",
        0x04C4 => "You must be a guest in this house to use that portal.",
        0x04E3 => "That item is of the wrong type to be placed on this hook.",
        0x04E7 => "You can't swear allegiance while you own a monarch-only house.",
        0x0512 => "You are now using the maximum number of hooks.",
        0x0513 => "You are no longer using the maximum number of hooks.",
        0x0516 => "You are not permitted to use that hook.",
        0x0532 => "You must wait 30 days after buying a house before any character on this account may buy another (apartments excepted).",
        0x054E => "The hook holds nothing usable, and only the house's owner can open it.",
        0x054F => "The hook holds nothing usable. Show your hooks to make the hook openable.",
        0x0564 => "Only the character who owns the house may use this command.",
        0x051D => "Turbine Chat is enabled.",
        0x058D => "You cannot use that item.",
        _ when WeenieErrorText.Plain.TryGetValue(code, out var text) => text,
        _ => $"(error 0x{code:X4})",
    };
}
