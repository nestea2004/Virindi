namespace AcClient.Core.World.Chess;

/// <summary>A side, by the server's numbers. White are the drudges and move first, Black the mosswarts.</summary>
public enum ChessColour { None = -1, White = 0, Black = 1 }

public enum ChessKind { Pawn, Rook, Knight, Bishop, Queen, King }

public readonly record struct ChessPiece(ChessColour Colour, ChessKind Kind);

/// <summary>A square, as the server counts them: X 0-7 is a-h, Y 0-7 is 1-8 (White starts on 0 and 1).</summary>
public readonly record struct ChessSquare(int X, int Y)
{
    public bool OnBoard => X is >= 0 and < 8 && Y is >= 0 and < 8;
    public override string ToString() => OnBoard ? $"{(char)('a' + X)}{Y + 1}" : "-";
}

/// <summary>
/// The pieces and the rules. The server has the last word on every move; this shows where a piece
/// may go and works out what a move does beyond from and to (castling, en passant, promotion),
/// which the server doesn't spell out. A pawn that reaches the end always becomes a queen.
/// </summary>
public sealed class ChessBoard
{
    private static readonly (int X, int Y)[] Straight = [(0, 1), (1, 0), (0, -1), (-1, 0)];
    private static readonly (int X, int Y)[] Diagonal = [(1, 1), (1, -1), (-1, -1), (-1, 1)];
    private static readonly (int X, int Y)[] Around = [.. Straight, .. Diagonal];
    private static readonly (int X, int Y)[] Jumps = [(1, 2), (2, 1), (2, -1), (1, -2), (-1, -2), (-2, -1), (-2, 1), (-1, 2)];

    private readonly ChessPiece?[] _at = new ChessPiece?[64];
    // Whether the rook that started on this square, and its king, may still castle.
    private readonly HashSet<ChessSquare> _castle = [new(0, 0), new(7, 0), new(0, 7), new(7, 7)];
    private ChessSquare? _passed; // the square a pawn has just jumped over

    public ChessColour Turn { get; private set; } = ChessColour.White;

    public ChessPiece? this[ChessSquare s] => s.OnBoard ? _at[s.X + s.Y * 8] : null;

    private void Put(ChessSquare s, ChessPiece? piece) => _at[s.X + s.Y * 8] = piece;

    public static ChessColour Other(ChessColour c) => c == ChessColour.White ? ChessColour.Black : ChessColour.White;

    public ChessBoard()
    {
        ChessKind[] back = [ChessKind.Rook, ChessKind.Knight, ChessKind.Bishop, ChessKind.Queen, ChessKind.King, ChessKind.Bishop, ChessKind.Knight, ChessKind.Rook];
        for (int x = 0; x < 8; x++)
        {
            Put(new(x, 0), new(ChessColour.White, back[x]));
            Put(new(x, 1), new(ChessColour.White, ChessKind.Pawn));
            Put(new(x, 6), new(ChessColour.Black, ChessKind.Pawn));
            Put(new(x, 7), new(ChessColour.Black, back[x]));
        }
    }

    private ChessBoard(ChessBoard from)
    {
        from._at.CopyTo(_at, 0);
        _castle = [.. from._castle];
        _passed = from._passed;
        Turn = from.Turn;
    }

    /// <summary>Where the piece on a square may go: nothing for an empty square or the side not to move.</summary>
    public IReadOnlyList<ChessSquare> Moves(ChessSquare from)
    {
        if (this[from] is not { } piece || piece.Colour != Turn) return [];
        return Reach(from, piece).Where(to => this[to]?.Kind != ChessKind.King && !LeavesInCheck(from, to)).ToList();
    }

    private bool LeavesInCheck(ChessSquare from, ChessSquare to)
    {
        var after = new ChessBoard(this);
        after.Play(from, to);
        return after.InCheck(Turn);
    }

    public bool HasMoves => Squares.Any(s => Moves(s).Count > 0);
    public bool IsCheckmate => InCheck(Turn) && !HasMoves;

    public static IEnumerable<ChessSquare> Squares => Enumerable.Range(0, 64).Select(i => new ChessSquare(i % 8, i / 8));

    public bool InCheck(ChessColour side)
    {
        foreach (var s in Squares)
            if (this[s] is { Kind: ChessKind.King } king && king.Colour == side) return Attacked(s, Other(side));
        return false;
    }

    /// <summary>Whether a side could take on this square.</summary>
    private bool Attacked(ChessSquare target, ChessColour by)
    {
        foreach (var from in Squares)
        {
            if (this[from] is not { } piece || piece.Colour != by) continue;
            if (piece.Kind == ChessKind.Pawn)
            {
                if (target.Y - from.Y == Forward(by) && Math.Abs(target.X - from.X) == 1) return true;
            }
            else if (Lines(from, piece).Contains(target)) return true;
        }
        return false;
    }

    private static int Forward(ChessColour side) => side == ChessColour.White ? 1 : -1;

    /// <summary>The squares a piece other than a pawn reaches, castling aside.</summary>
    private IEnumerable<ChessSquare> Lines(ChessSquare from, ChessPiece piece)
    {
        var steps = piece.Kind switch
        {
            ChessKind.Rook => Straight,
            ChessKind.Bishop => Diagonal,
            ChessKind.Knight => Jumps,
            _ => Around,
        };
        bool once = piece.Kind is ChessKind.Knight or ChessKind.King;
        foreach (var (dx, dy) in steps)
            for (var to = new ChessSquare(from.X + dx, from.Y + dy); to.OnBoard; to = new(to.X + dx, to.Y + dy))
            {
                var there = this[to];
                if (there?.Colour != piece.Colour) yield return to;
                if (there is not null || once) break;
            }
    }

    private IEnumerable<ChessSquare> Reach(ChessSquare from, ChessPiece piece)
    {
        if (piece.Kind != ChessKind.Pawn)
        {
            foreach (var to in Lines(from, piece)) yield return to;
            if (piece.Kind != ChessKind.King || from != new ChessSquare(4, piece.Colour == ChessColour.White ? 0 : 7) || InCheck(piece.Colour)) yield break;
            foreach (int side in new[] { 1, -1 })
            {
                var rook = new ChessSquare(side > 0 ? 7 : 0, from.Y);
                if (!_castle.Contains(rook) || this[rook] != new ChessPiece(piece.Colour, ChessKind.Rook)) continue;
                bool clear = true;
                for (int x = from.X + side; x != rook.X; x += side) clear &= this[new(x, from.Y)] is null;
                // Not through check; landing in it is ruled out with every other move.
                if (clear && !Attacked(new(from.X + side, from.Y), Other(piece.Colour))) yield return new(from.X + 2 * side, from.Y);
            }
            yield break;
        }

        int up = Forward(piece.Colour);
        var one = new ChessSquare(from.X, from.Y + up);
        if (one.OnBoard && this[one] is null)
        {
            yield return one;
            var two = new ChessSquare(from.X, from.Y + 2 * up);
            if (from.Y == (piece.Colour == ChessColour.White ? 1 : 6) && this[two] is null) yield return two;
        }
        foreach (int dx in new[] { -1, 1 })
        {
            var to = new ChessSquare(from.X + dx, from.Y + up);
            if (to.OnBoard && (this[to] is { } there ? there.Colour != piece.Colour : to == _passed)) yield return to;
        }
    }

    /// <summary>Makes a move the server has made, without asking whether it is allowed.</summary>
    public void Play(ChessSquare from, ChessSquare to)
    {
        if (!to.OnBoard || this[from] is not { } piece) return;
        if (piece.Kind == ChessKind.Pawn && from.X != to.X && this[to] is null) Put(new(to.X, from.Y), null); // en passant
        if (piece.Kind == ChessKind.King && Math.Abs(to.X - from.X) == 2)
        {
            int side = Math.Sign(to.X - from.X);
            var rook = new ChessSquare(side > 0 ? 7 : 0, from.Y);
            Put(new(to.X - side, from.Y), this[rook]);
            Put(rook, null);
        }
        Put(from, null);
        Put(to, piece.Kind == ChessKind.Pawn && to.Y is (0 or 7) ? piece with { Kind = ChessKind.Queen } : piece);

        _castle.Remove(from);
        _castle.Remove(to);
        if (piece.Kind == ChessKind.King) _castle.RemoveWhere(s => s.Y == (piece.Colour == ChessColour.White ? 0 : 7));
        _passed = piece.Kind == ChessKind.Pawn && Math.Abs(to.Y - from.Y) == 2 ? new(from.X, (from.Y + to.Y) / 2) : null;
        Turn = Other(piece.Colour);
    }

    /// <summary>The side to move lets its turn go by.</summary>
    public void Pass()
    {
        _passed = null;
        Turn = Other(Turn);
    }
}
