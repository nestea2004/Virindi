using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation
{
    /// <summary>What navigation needs of the game beyond the shared host.</summary>
    public partial interface IBotHost
    {
        /// <summary>
        /// The player's position as best known: the client's own prediction while it moves the
        /// character (the server's echo trails behind), else the last position the server sent.
        /// </summary>
        Position? NavPosition { get; }
        /// <summary>The player is pressing movement keys (or just let go): macro steering is held off meanwhile.</summary>
        bool NavPlayerControlling { get; }
        /// <summary>A teleport (portal, recall) is under way.</summary>
        bool NavTeleporting { get; }
        DoorState NavDoorState(WorldObject door) => Interactions.GetDoorState(door, null);
        /// <summary>Jumps (power 0..1), as a stuck recovery.</summary>
        void NavJump(float power);
        /// <summary>Leaps the way the keys in <paramref name="leap"/> point, at its exact heading.</summary>
        void NavJump(NavLeap leap);
        /// <summary>How many times the character has left the ground by jumping.</summary>
        int NavJumps { get; }
        /// <summary>The character is in the air, jumping or falling.</summary>
        bool NavAirborne { get; }
        /// <summary>Holds a sidestep: -1 left, 1 right, 0 none.</summary>
        void NavStrafe(int direction);
        /// <summary>Holds the forward (-1 back) and turn (-1 left) keys, for a macro that steers by keys; 0 none.</summary>
        void NavHold(int forward, int turn);
        /// <summary>
        /// Sends a line as if the player typed it in the chat box: speech, or a command ("/tell",
        /// "/lt ...") handled the way the chat box handles it (route chat waypoints).
        /// </summary>
        void NavChat(string text);
        /// <summary>RynthNav's navmeshes, for walking round walls; null when there are none.</summary>
        NavMeshPaths? NavPaths => null;
        /// <summary>Ways through dungeons and buildings from the game's own rooms; null without the dat.</summary>
        CellPaths? CellPaths => null;
    }

    public sealed partial class GameClientBotHost
    {
        private INavSteering? NavSteering => Steering as INavSteering;

        public Position? NavPosition => NavSteering?.Position ?? Player?.Position;
        public bool NavPlayerControlling => NavSteering?.PlayerControlling ?? false;
        public DoorState NavDoorState(WorldObject door) =>
            Interactions.GetDoorState(door, Client.Motions.GetValueOrDefault(door.Guid));
        /// <summary>
        /// In portal space, as bots and plugins see it: from the teleport until a moment after
        /// landing (see <see cref="PortalSpace.SeenAsPortaling"/>).
        /// </summary>
        public bool NavTeleporting => PortalSpace.SeenAsPortaling(Client.IsTeleporting, Client.TeleportEndedAt, Environment.TickCount64);
        public void NavJump(float power) => NavSteering?.Jump(power);
        public void NavJump(NavLeap leap) => NavSteering?.Jump(leap);
        public int NavJumps => NavSteering?.Jumps ?? 0;
        public bool NavAirborne => NavSteering?.Airborne ?? false;
        public void NavStrafe(int direction) => NavSteering?.Strafe(direction);
        public void NavHold(int forward, int turn) => NavSteering?.Hold(forward, turn);

        /// <summary>RynthNav's navmeshes (set by the UI when its NavData folder is there).</summary>
        public NavMeshPaths? NavPaths { get; set; }

        /// <summary>Ways through dungeons and buildings (set by the UI once the dat is open).</summary>
        public CellPaths? CellPaths { get; set; }

        /// <summary>The chat box's own input handling (set by the UI); true when it took the line.</summary>
        public Func<string, bool>? NavChatInput { get; set; }

        public void NavChat(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || NavChatInput?.Invoke(text) == true) return;
            if (text.TrimStart().StartsWith('/')) Notify("Can't run \"" + text + "\" here.");
            else Say(text);
        }
    }
}

namespace AcClient.Core.Automation.Nav
{
    /// <summary>
    /// Steering by the client's own movement with the extras navigation uses: where the
    /// character is predicted to be, whether the player has taken the keys, a jump and a sidestep.
    /// </summary>
    public interface INavSteering : ISteering
    {
        /// <summary>The predicted position, or null before the server placed the player.</summary>
        Position? Position { get; }
        /// <summary>True while the player's own movement keys override the macro.</summary>
        bool PlayerControlling { get; }
        void Jump(float power);
        void Jump(NavLeap leap);
        /// <summary>Jumps made so far, the player's own too.</summary>
        int Jumps { get; }
        bool Airborne { get; }
        void Strafe(int direction);
        void Hold(int forward, int turn);
    }
}

namespace AcClient.Core.Automation.Nav
{
    /// <summary>
    /// ACE sends the new position right behind the teleport, so the client is in portal space for
    /// only a moment; metas and plugins that look once a tick ("Portalspace Exited", isportaling[])
    /// never saw it, and a recall loop used its gem forever. They see portal space until
    /// <see cref="Linger"/> after landing, about as long as the retail client's portal tunnel lasts at least.
    /// </summary>
    public static class PortalSpace
    {
        public const long Linger = 1500;

        /// <param name="endedAt">Environment.TickCount64 when the last teleport landed (0: none yet).</param>
        public static bool SeenAsPortaling(bool teleporting, long endedAt, long now) =>
            teleporting || (endedAt != 0 && now - endedAt < Linger);
    }
}
