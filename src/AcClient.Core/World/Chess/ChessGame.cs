using AcClient.Core.Messages;

namespace AcClient.Core.World.Chess;

public enum ChessStage { None, Joining, Waiting, Playing, Over }

/// <summary>
/// Your game of chess: follows what the server says and builds what to send. The status lines are
/// the original client's own. Your move shows once the server has made it, which is when the
/// piece in the world has walked there. One thread.
/// </summary>
public sealed class ChessGame
{
    private const string HowTo = "To join a game, select and use the game board.";
    private const string YourMove = "It is your turn to move.", TheirMove = "Waiting for your opponent to move.";

    /// <summary>The server's reasons for refusing a move, in the original client's words.</summary>
    private static string Reason(int result) => result switch
    {
        -3 => "Its not your turn, please wait for your opponents move.",
        -100 => "The selected piece cannot move that direction",
        -101 => "The selected piece cannot move that far",
        -102 => "You tried to move an empty square",
        -103 => "The selected piece is not yours",
        -104 => "You cannot move off the board",
        -105 => "You cannot attack your own pieces",
        -106 => "That move would put you in check",
        -107 => "You can only move through empty squares",
        -108 => "You cannot castle out of check",
        -109 => "You cannot castle through check",
        -110 => "You cannot castle after moving the King or Rook",
        _ => "That move is invalid",
    };

    /// <summary>Sends an action (built with the next action number); false when there is no connection.</summary>
    public required Func<Func<uint, GameMessage>, bool> Send { private get; init; }

    public ChessStage Stage { get; private set; }
    public ChessBoard Board { get; private set; } = new();
    /// <summary>The game board in the world.</summary>
    public uint BoardId { get; private set; }
    public ChessColour Colour { get; private set; } = ChessColour.None;
    public string Status { get; private set; } = HowTo;
    /// <summary>The move sent and not answered yet.</summary>
    public (ChessSquare From, ChessSquare To)? Pending { get; private set; }
    /// <summary>The last move made, by either side.</summary>
    public (ChessSquare From, ChessSquare To)? Last { get; private set; }
    public bool OpponentOffers { get; private set; }
    public bool YouOffer { get; private set; }

    /// <summary>In a game or waiting for one: Resign has something to end.</summary>
    public bool Engaged => Stage is ChessStage.Waiting or ChessStage.Playing;
    public bool CanMove => Stage == ChessStage.Playing && Board.Turn == Colour && Pending is null;

    /// <summary>Something changed. True: worth saying even when the window is closed.</summary>
    public event Action<bool>? Changed;

    private void Now(string status, bool tell = true)
    {
        Status = status;
        Changed?.Invoke(tell);
    }

    /// <summary>You used a game board.</summary>
    public void Join(uint board)
    {
        if (Engaged)
        {
            Now(board == BoardId ? "You are already playing this game." : "You are already playing another game.");
            return;
        }
        if (!Send(seq => ChessMessages.Join(seq, board))) return;
        Clear(board, ChessStage.Joining);
        Now("Attempting to join game, please wait...");
    }

    private void Clear(uint board, ChessStage stage)
    {
        (BoardId, Stage, Board, Colour) = (board, stage, new ChessBoard(), ChessColour.None);
        (Pending, Last, OpponentOffers, YouOffer) = (null, null, false, false);
    }

    /// <summary>Asks the server for a move; only ones the rules allow are sent.</summary>
    public bool Move(ChessSquare from, ChessSquare to)
    {
        if (!CanMove || !Board.Moves(from).Contains(to) || !Send(seq => ChessMessages.Move(seq, from, to))) return false;
        Pending = (from, to);
        Now("Move in progress.", tell: false);
        return true;
    }

    /// <summary>Offers a stalemate, agrees to your opponent's, or takes your own offer back.</summary>
    public void Stalemate()
    {
        if (Stage != ChessStage.Playing) return;
        bool offer = !YouOffer;
        if (!Send(seq => ChessMessages.Stalemate(seq, offer))) return;
        YouOffer = offer;
        Changed?.Invoke(false);
    }

    public void Resign()
    {
        if (Engaged) Send(ChessMessages.Quit);
    }

    public void Handle(ChessEvent e)
    {
        if (e is ChessEvent.Joined joined)
        {
            if (Engaged) return;
            bool on = joined.Colour is ChessColour.White or ChessColour.Black;
            Clear(joined.Board, on ? ChessStage.Waiting : ChessStage.None);
            Colour = on ? joined.Colour : ChessColour.None;
            Now(on ? "You have joined the game, waiting for all players to be ready." : "You could not join that game.");
            return;
        }
        if (!Engaged || (e.Board != BoardId && e.Board != 0)) return;
        switch (e)
        {
            case ChessEvent.Started started:
                Stage = ChessStage.Playing;
                if (started.First != Board.Turn) Board.Pass();
                Now(started.First == Colour ? "The game has begun, it is your turn to move." : "The game has begun, waiting for your opponent to move.");
                break;
            case ChessEvent.MoveAnswered answer:
                if (Pending is not { } move) break;
                Pending = null;
                if (answer.Result <= 0)
                {
                    Now(Reason(answer.Result).TrimEnd('.') + ", try again.");
                    break;
                }
                Board.Play(move.From, move.To);
                Last = move;
                Now(TheirMove + (Board.InCheck(Board.Turn) ? "  Your opponent is in Check." : ""), tell: false);
                break;
            case ChessEvent.OpponentMoved { From: { } from, To: { } to }:
                Board.Play(from, to);
                Last = (from, to);
                Now((Board.InCheck(Colour) ? "You are in check!  " : "") + YourMove);
                break;
            case ChessEvent.OpponentMoved:
                if (Board.Turn != Colour) Board.Pass();
                Now(YourMove);
                break;
            case ChessEvent.StalemateOffered offer:
                OpponentOffers = offer.Offered;
                Now(offer.Offered
                    ? "Your opponent has declared a stalemate.  To agree, press your stalemate button."
                    : "Your opponent has retracted their offer of stalemate.");
                break;
            case ChessEvent.Over over:
                Finish(over.Winner);
                break;
        }
    }

    private void Finish(int winner)
    {
        if (winner == ChessEvent.Over.Closed)
        {
            Clear(0, ChessStage.None);
            Now(HowTo, tell: false);
            return;
        }
        Stage = ChessStage.Over;
        (Pending, OpponentOffers, YouOffer) = (null, false, false);
        bool mate = winner >= 0 && Board.IsCheckmate;
        Now((winner < 0 ? "The game has ended in a stalemate."
            : winner == (int)Colour ? mate ? "You have checkmated your opponent!" : "You are victorious!"
            : mate ? "You have been checkmated!" : "You have been defeated!") + "  " + HowTo);
    }
}
