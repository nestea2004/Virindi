using AcClient.Core.Messages;
using AcClient.Core.World.Social;
using Godot;

namespace Virindi.Ui.Social;

/// <summary>
/// How chat lines look: a colour per category, built from <see cref="Palette"/>'s chat colours,
/// and the retail wording ("Bob says, ...", "Bob tells you, ...", "You think, ..." for a tell to yourself).
/// </summary>
public static class ChatStyle
{
    // The game's chat colours, as AC++ draws its chat lines (ACUI layouts/windows/chat).
    public static readonly Color Speech = Color.FromHtml("#FFFFFF");
    public static readonly Color Tell = Color.FromHtml("#FFFF3E");
    public static readonly Color OutgoingTell = Color.FromHtml("#D2D263");
    public static readonly Color Emote = Color.FromHtml("#D2D2C7");
    public static readonly Color Fellowship = Color.FromHtml("#FFFF3E");
    public static readonly Color Allegiance = Color.FromHtml("#ED921E");
    public static readonly Color Room = Color.FromHtml("#B4DCEF");
    public static readonly Color Trade = Room;
    public static readonly Color Lfg = Room;
    public static readonly Color Roleplay = Room;
    public static readonly Color Advancement = Color.FromHtml("#3EDCDC");
    public static readonly Color Magic = Color.FromHtml("#3EBEFF");
    public static readonly Color CombatSelf = Color.FromHtml("#F47571");
    public static readonly Color CombatEnemy = Color.FromHtml("#FF3E3E");
    public static readonly Color System = Color.FromHtml("#7FFF7E");
    public static readonly Color Broadcast = Color.FromHtml("#FF7EFF");
    public static readonly Color Error = Color.FromHtml("#FF3E3E");
    public static readonly Color Timestamp = Color.FromHtml("#A8A49A");

    /// <summary>A category's colour (the filter editor's labels).</summary>
    public static Color Of(ChatCategory category) => category switch
    {
        ChatCategory.Speech => Speech,
        ChatCategory.Emote => Emote,
        ChatCategory.Tell => Tell,
        ChatCategory.Fellowship => Fellowship,
        ChatCategory.Allegiance => Allegiance,
        ChatCategory.General or ChatCategory.Society or ChatCategory.Trade or ChatCategory.Lfg or ChatCategory.Roleplay => Room,
        ChatCategory.Combat => CombatSelf,
        ChatCategory.Magic => Magic,
        _ => System,
    };

    /// <summary>A line's colour: by its message type where the game has one of its own, else its category's.</summary>
    public static Color Of(ChatLine line, ChatCategory category)
    {
        if (line.Channel is not null && line.Channel != "Tell") return Of(category);
        return line.Type switch
        {
            ChatMessageType.OutgoingTell => OutgoingTell,
            ChatMessageType.Tell or ChatMessageType.AdminTell => Tell,
            ChatMessageType.Advancement => Advancement,
            ChatMessageType.Magic or ChatMessageType.Spellcasting => Magic,
            ChatMessageType.CombatSelf or ChatMessageType.Combat => CombatSelf,
            ChatMessageType.CombatEnemy => CombatEnemy,
            ChatMessageType.Salvaging or ChatMessageType.Craft or ChatMessageType.System => System,
            ChatMessageType.WorldBroadcast or ChatMessageType.Broadcast when line.Sender == "" => Broadcast,
            ChatMessageType.Abuse or ChatMessageType.Help => Error,
            ChatMessageType.Allegiance => Allegiance,
            ChatMessageType.Fellowship => Fellowship,
            _ => Of(category),
        };
    }

    /// <summary>
    /// Splits a line into the text before the sender's name, the name (clickable; "" for none) and
    /// the text after it.
    /// </summary>
    public static (string Before, string Name, string After) Parts(ChatLine line)
    {
        if (line.ToSelf) return ("", "", $"You think, \"{line.Text}\"");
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
