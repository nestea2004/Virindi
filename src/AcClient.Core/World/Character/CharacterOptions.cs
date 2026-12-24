using AcClient.Core.Messages;

namespace AcClient.Core.World.Character;

/// <summary>
/// Character options the server keeps with the character. The PlayerDescription carries them as
/// two words of flags (CharacterOptions1 and 2); one is changed with Set Single Character Option
/// (game action 0x0005: the option's number, then 1 or 0). Numbers as ACE has them.
/// </summary>
public static class CharacterOptions
{
    public const uint SetSingleAction = 0x0005;

    /// <summary>The option number of "Use crafting chance of success dialog".</summary>
    public const uint UseCraftingChanceOfSuccessDialog = 0x1A;

    /// <summary>Its flag in CharacterOptions1 (off for new characters).</summary>
    public const uint UseCraftSuccessDialog = 0x80000000;

    public static GameMessage SetSingle(uint sequence, uint option, bool on) =>
        ClientMessages.GameAction(sequence, (GameActionType)SetSingleAction, w => w.Write(option).Write(on ? 1u : 0u));
}
