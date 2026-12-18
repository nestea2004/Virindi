namespace AcClient.Core.World.Interaction;

/// <summary>Readable text for the WeenieError codes a use can end with (UseDone, WeenieError events).</summary>
public static class WeenieErrors
{
    public const uint None = 0x0000;

    /// <summary>The message for a code, or null for <see cref="None"/>; unknown codes show their number.</summary>
    /// <summary>"_ can't be dropped": the item is attuned to its owner.</summary>
    public const uint AttunedItem = 0x0426;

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
        0x042A => "You are already attacking.",
        0x042C => "You don't have a target.",
        0x0450 => "You can't do that while trading.",
        0x0498 => "You have moved too far!",
        0x04AF => "The lock is already unlocked.",
        0x04B0 => "You can't lock or unlock that!",
        0x04B1 => "You can't lock or unlock what is open!",
        0x04B2 => "The key doesn't fit this lock.",
        0x04B3 => "The lock has been used too recently.",
        0x04B4 => "You aren't trained in lockpicking!",
        0x051D => "Turbine Chat is enabled.",
        0x058D => "You cannot use that item.",
        _ => $"(error 0x{code:X4})",
    };
}
