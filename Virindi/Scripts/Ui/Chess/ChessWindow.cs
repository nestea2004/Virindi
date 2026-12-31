using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.World.Chess;
using Godot;
using Virindi.Ui.Inventory;

namespace Virindi.Ui.Chess;

/// <summary>
/// The chess window, after the original's Game Center: the board with your side at the bottom, a
/// line saying what is going on, Stalemate and Resign. Click a piece of yours, then where it goes.
/// </summary>
public partial class ChessWindow : FramelessWindow
{
    private const int Side = 32, Top = 46, Cell = 52, Edge = Cell * 8;
    private const int Width = Edge + 2 * Side, Height = Top + Edge + 150;

    private readonly ChessGame _game;
    private readonly BoardView _board;
    private readonly Label _side, _status;
    private readonly Button _stalemate, _resign;

    /// <summary>Resign was pressed; the owner asks first.</summary>
    public event Action? ResignPressed;

    public ChessWindow(ChessGame game)
    {
        _game = game;
        Name = "Chess";
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));
        Line("Chess", PackArt.Bold, 16, PackArt.Name, new Rect2(18, 11, 100, 21));
        _side = Line("", PackArt.Regular, 14, PackArt.Dim, new Rect2(120, 11, Width - 170, 21));
        _side.HorizontalAlignment = HorizontalAlignment.Right;

        _board = new BoardView(game) { Position = new Vector2(Side, Top), Size = new Vector2(Edge, Edge) };
        AddChild(_board);

        _status = Line("", PackArt.Regular, 15, PackArt.Ink, new Rect2(18, Top + Edge + 28, Width - 36, 60));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.HorizontalAlignment = HorizontalAlignment.Center;

        const int Half = 200;
        _stalemate = Button("Stalemate", new Rect2(Width / 2 - Half - 6, Height - 52, Half, 34), game.Stalemate);
        _resign = Button("Resign", new Rect2(Width / 2 + 6, Height - 52, Half, 34), () => ResignPressed?.Invoke());
        Refresh();
    }

    private Label Line(string text, Font font, int size, Color colour, Rect2 at)
    {
        var label = PackArt.Text(text, font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        AddChild(label);
        return label;
    }

    private Button Button(string text, Rect2 at, Action pressed)
    {
        var b = PackArt.RedButton(text, at.Size);
        b.Position = at.Position;
        b.Pressed += pressed;
        AddChild(b);
        return b;
    }

    public void Open()
    {
        if (!Visible) Visible = true;
        MoveToFront();
        Refresh();
    }

    public void Close() => OnClosePressed();

    /// <summary>Shows the game as it is now.</summary>
    public void Refresh()
    {
        _side.Text = _game.Colour switch
        {
            ChessColour.White => "You play White, the drudges",
            ChessColour.Black => "You play Black, the mosswarts",
            _ => "",
        };
        _status.Text = _game.Status;
        _stalemate.Text = _game.YouOffer ? "Take back stalemate" : _game.OpponentOffers ? "Agree to stalemate" : "Stalemate";
        _stalemate.TooltipText = "The game ends without a winner when both players choose this.";
        _stalemate.Disabled = _game.Stage != ChessStage.Playing;
        _resign.Text = _game.Stage == ChessStage.Waiting ? "Stop waiting" : "Resign";
        _resign.Disabled = !_game.Engaged;
        _board.Refresh();
        QueueRedraw();
    }

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, 36);
        for (int i = 0; i < 8; i++)
        {
            var square = _board.At(i, i);
            Label(((char)('a' + square.X)).ToString(), new Vector2(Side + (i + 0.5f) * Cell, Top + Edge + 13));
            Label((square.Y + 1).ToString(), new Vector2(Side - 13, Top + (i + 0.5f) * Cell));
        }
    }

    private void Label(string text, Vector2 centre)
    {
        var font = PackArt.Regular;
        var size = font.GetStringSize(text, fontSize: 13);
        DrawString(font, (centre + new Vector2(-size.X / 2, (font.GetAscent(13) - font.GetDescent(13)) / 2)).Round(), text, fontSize: 13, modulate: PackArt.Dim);
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    /// <summary>The 8 by 8 squares and the pieces on them.</summary>
    private sealed partial class BoardView(ChessGame game) : Control
    {
        private static readonly Color Light = Color.FromHtml("#B79A6C"), Dark = Color.FromHtml("#6A4A30"), Rim = Color.FromHtml("#907854"),
            LastMove = new(0.95f, 0.85f, 0.3f, 0.28f), Chosen = new(1f, 0.92f, 0.45f, 0.55f), Check = new(0.9f, 0.1f, 0.05f, 0.5f), Hint = new(0.08f, 0.05f, 0.03f, 0.5f);
        // Windows' own symbol font has the chess pieces; the solid ones serve both sides.
        private static readonly Font Pieces = new SystemFont { FontNames = ["Segoe UI Symbol", "DejaVu Sans"], AllowSystemFallback = true };
        private const int PieceSize = 40;

        private ChessSquare? _from;
        private IReadOnlyList<ChessSquare> _to = [];

        /// <summary>The square drawn in this column and row: your own side is at the bottom.</summary>
        public ChessSquare At(int column, int row) => game.Colour == ChessColour.Black ? new(7 - column, row) : new(column, 7 - row);

        private Rect2 Place(ChessSquare s) => new(new Vector2(game.Colour == ChessColour.Black ? 7 - s.X : s.X, game.Colour == ChessColour.Black ? s.Y : 7 - s.Y) * Cell, new Vector2(Cell, Cell));

        public void Refresh()
        {
            if (!game.CanMove) Choose(null);
            QueueRedraw();
        }

        private void Choose(ChessSquare? from)
        {
            _from = from;
            _to = from is { } f ? game.Board.Moves(f) : [];
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click) return;
            AcceptEvent();
            GetParent<Control>().MoveToFront();
            if (!game.CanMove || !new Rect2(Vector2.Zero, Size).HasPoint(click.Position)) return;
            var square = At(Math.Min(7, (int)(click.Position.X / Cell)), Math.Min(7, (int)(click.Position.Y / Cell)));
            if (_from is { } from && _to.Contains(square)) game.Move(from, square);
            else Choose(square != _from && game.Board[square]?.Colour == game.Colour ? square : null);
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size).Grow(2), Rim);
            var board = game.Board;
            bool playing = game.Stage is ChessStage.Playing or ChessStage.Over;
            foreach (var s in ChessBoard.Squares)
            {
                var place = Place(s);
                DrawRect(place, (s.X + s.Y) % 2 == 0 ? Dark : Light);
                if (game.Last is { } last && (s == last.From || s == last.To)) DrawRect(place, LastMove);
                if (s == _from || game.Pending is { } sent && (s == sent.From || s == sent.To)) DrawRect(place, Chosen);
                var piece = board[s];
                if (playing && piece is { Kind: ChessKind.King } king && king.Colour == board.Turn && board.InCheck(king.Colour)) DrawRect(place, Check);
                if (piece is { } p) DrawPiece(p, place, game.Stage is ChessStage.None or ChessStage.Joining ? 0.35f : 1f);
                if (!_to.Contains(s)) continue;
                if (piece is null) DrawCircle(place.GetCenter(), 8, Hint, antialiased: true);
                else DrawArc(place.GetCenter(), Cell / 2f - 4, 0, Mathf.Tau, 40, Hint, 4, antialiased: true);
            }
        }

        private void DrawPiece(ChessPiece piece, Rect2 place, float alpha)
        {
            string glyph = piece.Kind switch
            {
                ChessKind.King => "\u265A", ChessKind.Queen => "\u265B", ChessKind.Rook => "\u265C",
                ChessKind.Bishop => "\u265D", ChessKind.Knight => "\u265E", _ => "\u265F",
            };
            bool white = piece.Colour == ChessColour.White;
            var fill = white ? new Color(0.97f, 0.94f, 0.85f, alpha) : new Color(0.1f, 0.08f, 0.07f, alpha);
            var line = white ? new Color(0.1f, 0.07f, 0.05f, alpha) : new Color(0.85f, 0.76f, 0.58f, alpha);
            float width = Pieces.GetStringSize(glyph, fontSize: PieceSize).X;
            var at = new Vector2(place.GetCenter().X - width / 2, place.GetCenter().Y + PieceSize * 0.36f).Round();
            DrawStringOutline(Pieces, at, glyph, fontSize: PieceSize, size: white ? 5 : 3, modulate: line);
            DrawString(Pieces, at, glyph, fontSize: PieceSize, modulate: fill);
        }
    }
}
