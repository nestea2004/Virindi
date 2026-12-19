using AcClient.Core.Messages;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.World.Appraisal;

/// <summary>Writing an inscription on an item you carry: who may, and the message that does it.</summary>
public static class Inscribing
{
    public const uint SetAction = 0x00BF;

    /// <summary>The most an inscription holds here: long enough for a note, short enough for the inspect window.</summary>
    public const int MaxLength = 250;

    /// <summary>
    /// The server's rule: the item is inscribable, yours (carried or worn), and nobody else has
    /// inscribed it. Only the item's own appraisal says who did, so it has to have arrived.
    /// </summary>
    public static bool May(WorldObject item, ItemAppraisal appraisal, bool carried, string playerName)
    {
        if (!carried || (item.Details.DescriptionFlags & (uint)ObjectDescriptionFlags.Inscribable) == 0) return false;
        string? scribe = appraisal.String(Prop.Str.ScribeName);
        return string.IsNullOrWhiteSpace(scribe) || (playerName.Length > 0 && scribe == playerName);
    }

    /// <summary>One paragraph, trimmed, no longer than <see cref="MaxLength"/>.</summary>
    public static string Clean(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return text.Length > MaxLength ? text[..MaxLength] : text;
    }

    /// <summary>Writes the inscription; an empty one removes it. The server sends no answer, so appraise the item again.</summary>
    public static GameMessage Set(uint seq, uint item, string text) =>
        ClientMessages.GameAction(seq, (GameActionType)SetAction, w => w.Write(item).WriteString16L(Clean(text)));
}
