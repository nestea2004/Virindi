using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Quests;

/// <summary>Where a contract stands, as the quests panel groups them.</summary>
public enum ContractStatus
{
    /// <summary>Everything is killed or collected: back to the one who pays.</summary>
    ReadyToHandIn,
    InProgress,
    /// <summary>Taken, but its quest isn't started (or can be started again).</summary>
    NotStarted,
    /// <summary>Done, and on its timer until it can be repeated.</summary>
    Waiting,
    Done,
}

/// <summary>One contract the character holds, as the server last described it.</summary>
/// <param name="Stage">1 available, 2 in progress, 3 done or waiting to repeat; above 4, the count so far plus 4.</param>
/// <param name="DoneAt">When its time runs out, or null.</param>
/// <param name="RepeatsAt">When it can be done again, or null.</param>
public sealed record HeldContract(uint Id, uint Stage, DateTimeOffset? DoneAt, DateTimeOffset? RepeatsAt)
{
    public const uint Available = 1, InProgress = 2, DoneOrPendingRepeat = 3, ProgressCounter = 4;

    /// <summary>How many are killed or collected so far.</summary>
    public int Count => Stage > ProgressCounter ? (int)Math.Min(Stage - ProgressCounter, int.MaxValue) : 0;

    /// <summary>Its status; <paramref name="needed"/> is how many it takes, when known.</summary>
    public ContractStatus StatusAt(DateTimeOffset now, int? needed) => Stage switch
    {
        DoneOrPendingRepeat when RepeatsAt is { } at => at > now ? ContractStatus.Waiting : ContractStatus.NotStarted,
        DoneOrPendingRepeat => ContractStatus.Done,
        InProgress or ProgressCounter => ContractStatus.InProgress,
        > ProgressCounter => needed is { } n && Count >= n ? ContractStatus.ReadyToHandIn : ContractStatus.InProgress,
        _ => ContractStatus.NotStarted,
    };
}

/// <summary>
/// The contracts the character holds. The server sends them all at login and each one again as its
/// quest moves on. Fed on the network thread; <see cref="All"/> is a snapshot a UI can keep.
/// </summary>
public sealed class ContractBook
{
    public const uint TableEvent = 0x0314, TrackerEvent = 0x0315, AbandonAction = 0x0316;

    private volatile IReadOnlyDictionary<uint, HeldContract> _all = new Dictionary<uint, HeldContract>();

    /// <summary>By contract id.</summary>
    public IReadOnlyDictionary<uint, HeldContract> All => _all;

    /// <summary>Raised after any change (network thread).</summary>
    public event Action? Changed;

    /// <summary>Applies one game event; false when it isn't about contracts.</summary>
    public bool Apply(uint eventType, ref PacketReader r, DateTimeOffset now)
    {
        switch (eventType)
        {
            case TableEvent:
            {
                int count = r.ReadUInt16();
                r.ReadUInt16(); // buckets
                var all = new Dictionary<uint, HeldContract>(count);
                for (int i = 0; i < count; i++)
                {
                    r.ReadUInt32(); // the id, repeated in the entry
                    var c = Read(ref r, now);
                    all[c.Id] = c;
                }
                _all = all;
                break;
            }
            case TrackerEvent:
            {
                var c = Read(ref r, now);
                bool gone = r.ReadUInt32() != 0;
                r.ReadUInt32(); // whether retail should show it on screen: here the player chooses that
                var all = new Dictionary<uint, HeldContract>(_all);
                if (gone) all.Remove(c.Id); else all[c.Id] = c;
                _all = all;
                break;
            }
            default: return false;
        }
        Changed?.Invoke();
        return true;
    }

    private static HeldContract Read(ref PacketReader r, DateTimeOffset now)
    {
        r.ReadUInt32(); // version
        uint id = r.ReadUInt32(), stage = r.ReadUInt32();
        return new HeldContract(id, stage, In(r.ReadDouble(), now), In(r.ReadDouble(), now));
    }

    /// <summary>Seconds from now as a time; null for none (0 or less) and for the server's "never" (thousands of years).</summary>
    private static DateTimeOffset? In(double seconds, DateTimeOffset now) =>
        seconds > 0 && seconds < 20 * 365 * 86400.0 ? now.AddSeconds(seconds) : null;

    /// <summary>Gives a contract up: the server answers with the contract marked gone.</summary>
    public static GameMessage Abandon(uint seq, uint contract) =>
        ClientMessages.GameAction(seq, (GameActionType)AbandonAction, w => w.Write(contract));
}
