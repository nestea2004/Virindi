using AcClient.Core.Messages;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation
{
    /// <summary>What the meta runner needs of the game beyond the shared host.</summary>
    public partial interface IBotHost
    {
        /// <summary>
        /// Sends a line of chat input as if the player typed it (speech, "/f", "/tell", "@" server
        /// commands, emotes). Returns false when the line is a command this host can't send.
        /// </summary>
        bool MetaChat(string line);

        /// <summary>A vendor's shop is open.</summary>
        bool MetaVendorOpen { get; }

        /// <summary>Sets one of the character's own game options by its retail name. False when it can't be set here.</summary>
        bool MetaPlayerOption(string name, bool on) => false;

        /// <summary>Swears allegiance to a player, or breaks from them. False when it can't be asked here.</summary>
        bool MetaAllegiance(uint player, bool swear) => false;
    }

    public sealed partial class GameClientBotHost
    {
        /// <summary>
        /// The client's own chat input handler, when the UI provides it: lines this host can't send
        /// itself (client commands like "/mt ...") are handed to it. Returns true when handled.
        /// </summary>
        public Func<string, bool>? MetaChatInput { get; set; }

        public bool MetaVendorOpen => Client.Vendor is not null;

        public bool MetaPlayerOption(string name, bool on)
        {
            if (!name.Equals("UseCraftSuccessDialog", StringComparison.OrdinalIgnoreCase)) return false;
            if (Client.CraftChanceDialog != on) Client.SetCraftChanceDialog(on);
            return true;
        }

        public bool MetaAllegiance(uint player, bool swear)
        {
            Client.SendAction(s => swear ? ChatMessages.SwearAllegiance(s, player) : ChatMessages.BreakAllegiance(s, player));
            return true;
        }

        public bool MetaChat(string line)
        {
            if (ChatCommand.Parse(line) is not { } c) return false;
            switch (c.Kind)
            {
                case ChatCommandKind.Say: Client.Say(c.Text); return true;
                case ChatCommandKind.Tell: Client.Tell(c.Target, c.Text); return true;
                case ChatCommandKind.Emote: Client.SendAction(s => ChatMessages.Emote(s, c.Text)); return true;
                case ChatCommandKind.SoulEmote: Client.SendAction(s => ChatMessages.SoulEmote(s, c.Text)); return true;
                case ChatCommandKind.Group when c.Channel != GroupChannel.Allegiance || Client.Social.Channels.Allegiance == 0:
                    Client.SendAction(s => ChatMessages.ChannelSend(s, c.Channel, c.Text));
                    return true;
                default:
                    return MetaChatInput?.Invoke(line) ?? false;
            }
        }
    }
}
