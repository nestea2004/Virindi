using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Chess;
using Xunit;

namespace AcClient.Core.Tests.Chess;

public class ChessTests
{
    private static ChessSquare S(string name) => new(name[0] - 'a', name[1] - '1');

    /// <summary>Plays "e2e4 e7e5 ..." and checks that each move is allowed.</summary>
    private static ChessBoard After(string moves)
    {
        var board = new ChessBoard();
        foreach (string m in moves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.Contains(S(m[2..]), board.Moves(S(m[..2])));
            board.Play(S(m[..2]), S(m[2..]));
        }
        return board;
    }

    private static string[] To(ChessBoard b, string from) => b.Moves(S(from)).Select(s => s.ToString()).Order().ToArray();

    private static int Count(string moves, int depth)
    {
        var board = After(moves);
        if (depth == 0) return 1;
        int n = 0;
        foreach (var from in ChessBoard.Squares)
            foreach (var to in board.Moves(from)) n += Count($"{moves} {from}{to}", depth - 1);
        return n;
    }

    [Fact]
    public void The_opening_has_the_known_number_of_positions()
    {
        Assert.Equal(20, Count("", 1));
        Assert.Equal(400, Count("", 2));
        Assert.Equal(8902, Count("", 3));
    }

    [Fact]
    public void Castling_moves_the_rook_and_not_through_check()
    {
        var b = After("e2e4 e7e5 g1f3 b8c6 f1c4 f8c5");
        Assert.Equal(["e2", "f1", "g1"], To(b, "e1"));
        b.Play(S("e1"), S("g1"));
        Assert.Equal(new ChessPiece(ChessColour.White, ChessKind.Rook), b[S("f1")]);
        Assert.Null(b[S("h1")]);

        // Black's bishop on a6 looks at f1: no castling through it.
        Assert.DoesNotContain("g1", To(After("e2e4 b7b6 g1f3 c8a6 g2g3 h7h6 f1h3 h6h5"), "e1"));
        // The king has moved and come back.
        Assert.DoesNotContain("g1", To(After("e2e4 e7e5 g1f3 b8c6 f1c4 f8c5 e1e2 a7a6 e2e1 a6a5"), "e1"));
        // Queen's side: b1 may be attacked, and the rook goes to d1.
        b = After("d2d4 d7d5 c1f4 c8f5 b1c3 b8c6 d1d2 d8d7");
        Assert.Contains("c1", To(b, "e1"));
        b.Play(S("e1"), S("c1"));
        Assert.Equal(ChessKind.Rook, b[S("d1")]!.Value.Kind);
        Assert.Null(b[S("a1")]);
    }

    [Fact]
    public void En_passant_only_right_away()
    {
        var b = After("e2e4 a7a6 e4e5 d7d5");
        Assert.Equal(["d6", "e6"], To(b, "e5"));
        b.Play(S("e5"), S("d6"));
        Assert.Null(b[S("d5")]);
        Assert.Equal(["e6"], To(After("e2e4 a7a6 e4e5 d7d5 a2a3 a6a5"), "e5"));
    }

    [Fact]
    public void A_pawn_at_the_end_is_a_queen()
    {
        var b = After("a2a4 b7b5 a4b5 a7a6 b5a6 c8b7 a6b7 h7h6 b7a8");
        Assert.Equal(new ChessPiece(ChessColour.White, ChessKind.Queen), b[S("a8")]);
    }

    [Fact]
    public void A_pinned_piece_stays_and_mate_and_stalemate_differ()
    {
        Assert.Equal([], To(After("e2e4 e7e5 d2d3 f8b4 b1c3 a7a6 a2a3 a6a5 a3a4 h7h6"), "c3"));
        var mate = After("f2f3 e7e5 g2g4 d8h4");
        Assert.True(mate.IsCheckmate);
        // Sam Loyd's ten-move stalemate.
        var stale = After("e2e3 a7a5 d1h5 a8a6 h5a5 h7h5 h2h4 a6h6 a5c7 f7f6 c7d7 e8f7 d7b7 d8d3 b7b8 d3h7 b8c8 f7g6 c8e6");
        Assert.False(stale.IsCheckmate);
        Assert.False(stale.HasMoves);
    }

    // ------------------------------------------------------------------ messages and the game

    private const uint Table = 0x7A9B2010;
    private readonly List<byte[]> _sent = [];

    private ChessGame Game() => new() { Send = make => { _sent.Add(make((uint)_sent.Count + 1).Payload.ToArray()); return true; } };

    private static ChessEvent Event(uint type, params int[] body)
    {
        var w = new PacketWriter();
        w.Write(Table);
        foreach (int v in body) w.Write(v);
        var r = new PacketReader(w.ToArray());
        var e = ChessMessages.Read(type, ref r)!;
        Assert.Equal(0, r.Remaining);
        return e;
    }

    private static ChessEvent Theirs(ChessColour side, string move) =>
        Event(ChessMessages.OpponentTurn, (int)side, 5, 0x50000002, S(move[..2]).X, S(move[..2]).Y, S(move[2..]).X, S(move[2..]).Y);

    private void Sent(params uint[] numbers) =>
        Assert.Equal(numbers, Enumerable.Range(1, _sent[^1].Length / 4 - 1).Select(i => BitConverter.ToUInt32(_sent[^1], i * 4)));

    [Fact]
    public void A_game_as_white_from_joining_to_mate()
    {
        var g = Game();
        g.Join(Table);
        Sent(0x0269, Table, uint.MaxValue);
        g.Handle(Event(ChessMessages.JoinResponse, 0));
        Assert.Equal((ChessStage.Waiting, ChessColour.White), (g.Stage, g.Colour));
        Assert.False(g.Move(S("e2"), S("e4"))); // nobody to play yet
        g.Handle(Event(ChessMessages.StartGame, 0));
        Assert.Equal("The game has begun, it is your turn to move.", g.Status);

        Assert.False(g.Move(S("e2"), S("e5")));
        string[] mine = ["e2e4", "f1c4", "d1h5", "h5f7"], theirs = ["e7e5", "b8c6", "g8f6"];
        for (int i = 0; i < mine.Length; i++)
        {
            Assert.True(g.Move(S(mine[i][..2]), S(mine[i][2..])));
            if (i == 0) Sent(0x026B, 4, 1, 4, 3);
            Assert.False(g.CanMove);
            Assert.NotNull(g.Board[S(mine[i][..2])]); // not until the server says so
            g.Handle(Event(ChessMessages.MoveResponse, i == 3 ? 0x0C02 : 1));
            Assert.Null(g.Board[S(mine[i][..2])]);
            if (i < theirs.Length) g.Handle(Theirs(ChessColour.Black, theirs[i]));
        }
        Assert.EndsWith("Your opponent is in Check.", g.Status);
        g.Handle(Event(ChessMessages.GameOver, 0));
        Assert.Equal(ChessStage.Over, g.Stage);
        Assert.StartsWith("You have checkmated your opponent!", g.Status);
        g.Join(Table); // and again
        Assert.Equal(ChessStage.Joining, g.Stage);
    }

    [Fact]
    public void As_black_a_refused_move_a_stalemate_offer_and_resigning()
    {
        var g = Game();
        g.Join(Table);
        g.Handle(Event(ChessMessages.JoinResponse, 1));
        g.Handle(Event(ChessMessages.StartGame, 0));
        Assert.False(g.CanMove);
        g.Handle(Theirs(ChessColour.White, "e2e4"));
        Assert.True(g.CanMove);
        Assert.True(g.Move(S("e7"), S("e5")));
        g.Handle(Event(ChessMessages.MoveResponse, -106));
        Assert.Equal("That move would put you in check, try again.", g.Status);
        Assert.True(g.CanMove);

        g.Handle(Event(ChessMessages.OpponentStalemate, 0, 1));
        Assert.True(g.OpponentOffers);
        g.Handle(Event(ChessMessages.OpponentStalemate, 0, 0));
        Assert.False(g.OpponentOffers);
        g.Stalemate();
        Sent(0x026E, 1);
        g.Stalemate();
        Sent(0x026E, 0);

        g.Join(Table + 1);
        Assert.Equal("You are already playing another game.", g.Status);
        g.Resign();
        Sent(0x026A);
        g.Handle(Event(ChessMessages.GameOver, 0));
        Assert.StartsWith("You have been defeated!", g.Status);
    }

    [Fact]
    public void A_full_board_and_leaving_before_anyone_comes()
    {
        var g = Game();
        g.Join(Table);
        g.Handle(Event(ChessMessages.JoinResponse, -1));
        Assert.Equal((ChessStage.None, "You could not join that game."), (g.Stage, g.Status));
        g.Join(Table);
        g.Handle(Event(ChessMessages.JoinResponse, 0));
        g.Handle(Event(ChessMessages.GameOver, -2));
        Assert.Equal(ChessStage.None, g.Stage);
        g.Handle(Event(ChessMessages.StartGame, 0)); // nothing of ours
        Assert.Equal(ChessStage.None, g.Stage);
    }
}
