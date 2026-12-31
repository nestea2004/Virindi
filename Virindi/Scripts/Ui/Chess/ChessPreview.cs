using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.World.Chess;
using Godot;

namespace Virindi.Ui.Chess;

/// <summary>
/// "--chess-preview [idle|white|black|mate|resign]": the chess window with a made-up server, which makes every
/// move you ask for and answers with one of its own at random. "white" and "black" are a few moves in.
/// "--click e2 e4": clicks those squares. "--shot file.png" saves a frame and quits.
/// </summary>
public partial class ChessPreview(string page) : Control
{
    private const uint Table = 1;
    private readonly Random _random = new(3);
    private ChessUi _ui = null!;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Screen.Backdrop(this);
        _ui = new ChessUi(make =>
        {
            var payload = make(1).Payload.ToArray();
            GD.Print("would send " + Convert.ToHexString(payload));
            uint action = BitConverter.ToUInt32(payload, 4);
            Callable.From(() => Answer(action)).CallDeferred();
            return true;
        }) { Say = text => GD.Print("chat: " + text) };
        AddChild(_ui);
        Callable.From(Start).CallDeferred();
    }

    private void Start()
    {
        _ui.Open();
        if (page != "idle")
        {
            bool black = page == "black";
            _ui.Handle(new ChessEvent.Joined(Table, black ? ChessColour.Black : ChessColour.White));
            _ui.Handle(new ChessEvent.Started(Table, ChessColour.White));
            string[] moves = page == "mate" ? ["f2f3", "e7e5", "g2g4", "d8h4"] : ["e2e4", "e7e5", "g1f3", "b8c6", "f1b5", "d7d6", "b5c6"];
            foreach (string m in page is "mate" or "black" ? moves : moves[..6])
                _ui.Handle(new ChessEvent.OpponentMoved(Table, Square(m[..2]), Square(m[2..])));
            if (page == "mate") _ui.Handle(new ChessEvent.Over(Table, 1));
            if (page == "resign") foreach (var b in _ui.Window.FindChildren("*", nameof(Button), true, false).Cast<Button>()) if (b.Text == "Resign") b.EmitSignal(BaseButton.SignalName.Pressed);
        }
        var args = OS.GetCmdlineUserArgs();
        int click = Array.IndexOf(args, "--click");
        if (click >= 0) foreach (string s in args.Skip(click + 1).TakeWhile(a => a.Length == 2)) Click(Square(s));
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
            GetTree().CreateTimer(1.5).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(args[shot + 1]); GetTree().Quit(); };
    }

    private static ChessSquare Square(string name) => new(name[0] - 'a', name[1] - '1');

    /// <summary>A real mouse press on a square, where the window shows it.</summary>
    private void Click(ChessSquare s)
    {
        bool black = _ui.Game.Colour == ChessColour.Black;
        var at = _ui.Window.GlobalPosition + new Vector2(32 + 52 * ((black ? 7 - s.X : s.X) + 0.5f), 46 + 52 * ((black ? s.Y : 7 - s.Y) + 0.5f));
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at }, inLocalCoords: true);
    }

    private void Answer(uint action)
    {
        if (action == ChessMessages.QuitAction) _ui.Handle(new ChessEvent.Over(Table, (int)ChessBoard.Other(_ui.Game.Colour)));
        if (action != ChessMessages.MoveAction) return;
        _ui.Handle(new ChessEvent.MoveAnswered(Table, 1));
        var replies = new List<(ChessSquare, ChessSquare)>();
        foreach (var from in ChessBoard.Squares) foreach (var to in _ui.Game.Board.Moves(from)) replies.Add((from, to));
        if (replies.Count == 0) { _ui.Handle(new ChessEvent.Over(Table, _ui.Game.Board.IsCheckmate ? (int)_ui.Game.Colour : ChessEvent.Over.Stalemate)); return; }
        var (a, b) = replies[_random.Next(replies.Count)];
        _ui.Handle(new ChessEvent.OpponentMoved(Table, a, b));
    }
}
