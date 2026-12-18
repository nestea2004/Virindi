using AcClient.Core.Messages;
using AcClient.Core.World.Social;
using Godot;

namespace Virindi.Ui.Social;

/// <summary>
/// How chat lines look: a colour per category, built from <see cref="Palette"/>'s chat colours,
/// and the retail wording ("Bob says, ...", "Bob tells you, ...").
/// </summary>
public static class ChatStyle
{
    public static readonly Color Fellowship = Palette.ChatChannel.Lerp(new Color(0.45f, 1f, 0.45f), 0.7f);
    public static readonly Color Allegiance = Palette.ChatChannel.Lerp(new Color(0.75f, 0.6f, 1f), 0.6f);
    public static readonly Color Trade = Palette.ChatChannel.Lerp(Palette.Gold, 0.65f);
    public static readonly Color Lfg = Palette.ChatChannel.Lerp(new Color(0.5f, 1f, 0.85f), 0.5f);
    public static readonly Color Roleplay = Palette.ChatChannel.Lerp(Palette.ChatTell, 0.35f);
    public static readonly Color Emote = Palette.ChatSpeech.Lerp(Palette.TextDim, 0.35f);
    public static readonly Color Magic = Palette.ChatChannel.Lerp(Palette.Mana, 0.4f).Lightened(0.15f);
    public static readonly Color Timestamp = Palette.TextDim;

    public static Color Of(ChatCategory category) => category switch
    {
        ChatCategory.Speech => Palette.ChatSpeech,
        ChatCategory.Emote => Emote,
        ChatCategory.Tell => Palette.ChatTell,
        ChatCategory.Fellowship => Fellowship,
        ChatCategory.Allegiance => Allegiance,
        ChatCategory.General or ChatCategory.Society => Palette.ChatChannel,
        ChatCategory.Trade => Trade,
        ChatCategory.Lfg => Lfg,
        ChatCategory.Roleplay => Roleplay,
        ChatCategory.Combat => Palette.ChatCombat,
        ChatCategory.Magic => Magic,
        _ => Palette.ChatSystem,
    };

    /// <summary>
    /// Splits a line into the text before the sender's name, the name (clickable; "" for none) and
    /// the text after it.
    /// </summary>
    public static (string Before, string Name, string After) Parts(ChatLine line)
    {
        string sender = line.Sender;
        string channel = line.Channel is null or "Tell" ? "" : $"[{line.Channel}] ";
        bool you = sender is "You" or "";

        if (line.Channel == "Tell" || line.Type is ChatMessageType.Tell or ChatMessageType.AdminTell)
            return sender == "" ? ("", "", line.Text) : ("", sender, $" tells you, \"{line.Text}\"");
        if (line.Type == ChatMessageType.Emote)
            return ("", sender, sender == "" ? line.Text : $" {line.Text}");
        if (line.Channel is not null)
            return sender == "" || you ? (channel + "You say, ", "", $"\"{line.Text}\"") : (channel, sender, $" says, \"{line.Text}\"");
        if (sender == "") return ("", "", line.Text);
        return line.Type is ChatMessageType.Speech or ChatMessageType.Broadcast
            ? ("", sender, $" says, \"{line.Text}\"")
            : ("", sender, $": {line.Text}");
    }
}
