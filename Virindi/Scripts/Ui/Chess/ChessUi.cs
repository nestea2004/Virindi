using System;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;
using AcClient.Core.World.Chess;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.Chess;

/// <summary>
/// Chess on the game boards in the towns: using a board joins the game there and opens the window,
/// which Chess in the Escape menu opens as well. With the window closed, chat says when it is your turn.
/// </summary>
public partial class ChessUi : Node
{
    private Action? _unbind;
    private QuestionWindow? _asking;
    private Control _root = null!;

    public ChessGame Game { get; }
    public ChessWindow Window { get; }

    /// <summary>Puts a line in the chat.</summary>
    public Action<string>? Say { get; set; }

    public ChessUi(Func<Func<uint, GameMessage>, bool> send)
    {
        Name = "Chess";
        Game = new ChessGame { Send = send };
        Window = new ChessWindow(Game) { Visible = false };
        Window.ResignPressed += AskResign;
        Game.Changed += OnChanged;
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Layer = 3 };
        AddChild(layer);
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = MenuKit.Theme };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_root);
        _root.AddChild(Window);
        var view = GetViewport().GetVisibleRect().Size;
        Window.Position = ((view - Window.Size) / 2 - new Vector2(0, 40)).Max(Vector2.Zero).Floor();
    }

    public override void _ExitTree() => _unbind?.Invoke();

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Window.Visible || !Keybinds.Matches(e, GameAction.Menu)) return;
        Window.Close();
        GetViewport().SetInputAsHandled();
    }

    public void Open() => Window.Open();

    /// <summary>A game board was used.</summary>
    public void Join(uint board)
    {
        Window.Open();
        Game.Join(board);
    }

    /// <summary>Something the server said about chess.</summary>
    public void Handle(ChessEvent e)
    {
        bool engaged = Game.Engaged;
        Game.Handle(e);
        if (!engaged && Game.Engaged || e is ChessEvent.Started) Window.Open();
        if (!Game.Engaged && _asking is { } asking) { _asking = null; asking.Close(); }
    }

    private void OnChanged(bool tell)
    {
        Window.Refresh();
        if (tell && !Window.Visible) Say?.Invoke("Chess: " + Game.Status);
    }

    private void AskResign()
    {
        if (Game.Stage == ChessStage.Waiting) { Game.Resign(); return; }
        _asking = QuestionWindow.Ask(_root, "Resign", "If a game is in progress, resigning will be recorded as your loss. Are you sure you want to resign?",
            ("Resign", () => { _asking = null; Game.Resign(); }), ("Cancel", () => _asking = null));
        _asking.Dismissed = () => _asking = null;
    }

    /// <summary>The usual wiring: the server's chess events in, yours out.</summary>
    public static ChessUi ForClient(GameClient client, Main main)
    {
        var ui = new ChessUi(make =>
        {
            try { client.SendAction(make); return true; }
            catch (InvalidOperationException) { return false; } // not connected
        });
        void OnMessage(GameMessage m)
        {
            if (m.Opcode != Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                if (ChessMessages.Read((uint)GameEventHeader.Read(ref r).Type, ref r) is { } e) main.Post(ui, () => ui.Handle(e));
            }
            catch (System.IO.EndOfStreamException) { }
        }
        client.UnhandledMessage += OnMessage;
        ui._unbind = () => client.UnhandledMessage -= OnMessage;
        return ui;
    }
}
