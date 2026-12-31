using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Chess;

/// <summary>What the server says about a game of chess.</summary>
public abstract record ChessEvent(uint Board)
{
    /// <summary>You are in, on this side, or (None) you couldn't join.</summary>
    public sealed record Joined(uint Board, ChessColour Colour) : ChessEvent(Board);
    /// <summary>Both sides are there; this one moves first.</summary>
    public sealed record Started(uint Board, ChessColour First) : ChessEvent(Board);
    /// <summary>What became of your move: above 0 it was made, otherwise why not.</summary>
    public sealed record MoveAnswered(uint Board, int Result) : ChessEvent(Board);
    /// <summary>Your opponent moved, or passed (no squares).</summary>
    public sealed record OpponentMoved(uint Board, ChessSquare? From, ChessSquare? To) : ChessEvent(Board);
    /// <summary>Your opponent offers a stalemate, or takes the offer back.</summary>
    public sealed record StalemateOffered(uint Board, bool Offered) : ChessEvent(Board);
    /// <summary>The winning side's number, <see cref="Stalemate"/>, or <see cref="Closed"/> for a game that never began.</summary>
    public sealed record Over(uint Board, int Winner) : ChessEvent(Board)
    {
        public const int Stalemate = -1, Closed = -2;
    }
}

/// <summary>The chess messages both ways.</summary>
public static class ChessMessages
{
    public const uint JoinResponse = 0x0281, StartGame = 0x0282, MoveResponse = 0x0283, OpponentTurn = 0x0284, OpponentStalemate = 0x0285, GameOver = 0x028C;
    public const uint JoinAction = 0x0269, QuitAction = 0x026A, MoveAction = 0x026B, StalemateAction = 0x026E;

    private const int Pass = 1, FromTo = 5; // the kinds of turn that matter here

    /// <summary>Reads a chess event from after the game event's header; null when it is something else.</summary>
    public static ChessEvent? Read(uint type, ref PacketReader r)
    {
        switch (type)
        {
            case JoinResponse: return new ChessEvent.Joined(r.ReadUInt32(), (ChessColour)r.ReadInt32());
            case StartGame: return new ChessEvent.Started(r.ReadUInt32(), (ChessColour)r.ReadInt32());
            case MoveResponse: return new ChessEvent.MoveAnswered(r.ReadUInt32(), r.ReadInt32());
            case OpponentTurn:
            {
                uint board = r.ReadUInt32();
                r.ReadInt32();  // the side that moved
                int kind = r.ReadInt32();
                r.ReadUInt32(); // the player who moved
                if (kind == Pass) return new ChessEvent.OpponentMoved(board, null, null);
                if (kind != FromTo) return null;
                var from = new ChessSquare(r.ReadInt32(), r.ReadInt32());
                return new ChessEvent.OpponentMoved(board, from, new ChessSquare(r.ReadInt32(), r.ReadInt32()));
            }
            case OpponentStalemate:
            {
                uint board = r.ReadUInt32();
                r.ReadInt32(); // the side that offers
                return new ChessEvent.StalemateOffered(board, r.ReadInt32() != 0);
            }
            case GameOver: return new ChessEvent.Over(r.ReadUInt32(), r.ReadInt32());
            default: return null;
        }
    }

    /// <summary>Asks to play at a board; -1 leaves the side to the server.</summary>
    public static GameMessage Join(uint seq, uint board) => Action(seq, JoinAction, w => w.Write(board).Write(-1));

    public static GameMessage Move(uint seq, ChessSquare from, ChessSquare to) =>
        Action(seq, MoveAction, w => w.Write(from.X).Write(from.Y).Write(to.X).Write(to.Y));

    /// <summary>Offers a stalemate or agrees to one; false takes the offer back.</summary>
    public static GameMessage Stalemate(uint seq, bool offer) => Action(seq, StalemateAction, w => w.Write(offer ? 1 : 0));

    /// <summary>Resigns, or stops waiting for an opponent.</summary>
    public static GameMessage Quit(uint seq) => Action(seq, QuitAction, null);

    private static GameMessage Action(uint seq, uint action, Action<PacketWriter>? body) => ClientMessages.GameAction(seq, (GameActionType)action, body);
}
