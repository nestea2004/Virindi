using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Character;

namespace AcClient.Core.Automation
{
    /// <summary>What the Mag-Tools macros need of the game beyond the shared host.</summary>
    public partial interface IBotHost
    {
        /// <summary>The server asked the player to confirm something (a craft's chance, a skill change, ...).</summary>
        event Action<MagTools.Macros.ConfirmationRequest>? MagConfirmationRequested;

        /// <summary>Answers a confirmation the server asked for.</summary>
        void MagAnswerConfirmation(MagTools.Macros.ConfirmationRequest request, bool yes);

        /// <summary>How the player has trained a skill (Untrained when unknown).</summary>
        SkillTraining MagSkillTraining(uint skill);

        /// <summary>Ground containers (chests, corpses) the player has open.</summary>
        IReadOnlyList<WorldObject> MagOpenContainerObjects { get; }
    }

    public sealed partial class GameClientBotHost
    {
        private Action<MagTools.Macros.ConfirmationRequest>? _magConfirmation;
        private bool _magConfirmationHooked;

        public event Action<MagTools.Macros.ConfirmationRequest>? MagConfirmationRequested
        {
            add
            {
                if (!_magConfirmationHooked)
                {
                    _magConfirmationHooked = true;
                    // The client has no handling of its own for confirmation requests: they arrive unhandled.
                    Client.UnhandledMessage += m =>
                    {
                        if (MagTools.Macros.ConfirmationRequest.TryRead(m) is { } request) Post(() => _magConfirmation?.Invoke(request));
                    };
                }
                _magConfirmation += value;
            }
            remove => _magConfirmation -= value;
        }

        public void MagAnswerConfirmation(MagTools.Macros.ConfirmationRequest request, bool yes) =>
            Client.SendAction(s => MagTools.Macros.ConfirmationRequest.Response(s, request, yes));

        public SkillTraining MagSkillTraining(uint skill) => Client.Character.FindSkill(skill)?.Training ?? SkillTraining.Untrained;

        public IReadOnlyList<WorldObject> MagOpenContainerObjects => Client.Inventory.OpenContainers;
    }
}

namespace AcClient.Core.Automation.MagTools.Macros
{
    /// <summary>The server's kinds of confirmation (ConfirmationType).</summary>
    public enum ConfirmationKind : uint
    {
        Undefined = 0, SwearAllegiance = 1, AlterSkill = 2, AlterAttribute = 3, Fellowship = 4, Craft = 5, Augmentation = 6, YesNo = 7,
    }

    /// <summary>
    /// A confirmation the server wants answered (game event 0x0274: kind, context, text); the
    /// answer is game action 0x0275 (kind, context, yes).
    /// </summary>
    public sealed record ConfirmationRequest(ConfirmationKind Kind, uint Context, string Text)
    {
        public const uint RequestEvent = 0x0274, ResponseAction = 0x0275;

        public static ConfirmationRequest? TryRead(GameMessage m)
        {
            if (m.Opcode != Opcode.GameEvent) return null;
            try
            {
                var r = m.Reader();
                var header = GameEventHeader.Read(ref r);
                if ((uint)header.Type != RequestEvent) return null;
                var kind = (ConfirmationKind)r.ReadUInt32();
                uint context = r.ReadUInt32();
                return new ConfirmationRequest(kind, context, r.ReadString16L());
            }
            catch (EndOfStreamException) { return null; }
        }

        public static GameMessage Response(uint sequence, ConfirmationRequest request, bool yes) =>
            ClientMessages.GameAction(sequence, (GameActionType)ResponseAction, w => { w.Write((uint)request.Kind); w.Write(request.Context); w.Write(yes ? 1u : 0u); });
    }
}
