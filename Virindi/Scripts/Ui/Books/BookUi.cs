using System;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Books;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.Books;

/// <summary>
/// Reading and writing: the window that opens when you use a book, a parchment or a sign. Books
/// you carry can be written in where the server allows it. Fed by the server's book events.
/// </summary>
public partial class BookUi : Node
{
    public BookState State { get; } = new();
    public BookWindow Window { get; }

    /// <summary>Sends one book action (built with the next action number).</summary>
    public Action<Func<uint, GameMessage>>? Send { get; set; }
    /// <summary>This character's guid.</summary>
    public Func<uint>? Me { get; set; }
    /// <summary>An object's name, for the window's title.</summary>
    public Func<uint, string?>? NameOf { get; set; }
    /// <summary>Whether a book is in your packs: only those can be written in.</summary>
    public Func<uint, bool>? IsCarried { get; set; }

    public BookUi()
    {
        Name = "Books";
        Window = new BookWindow(this) { Visible = false };
        State.Opened += Window.Arrived;
        State.PageArrived += _ => Window.Refresh();
        State.Answered += Window.Answered;
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Layer = 3 }; // over the packs and chests it is opened from
        AddChild(layer);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = MenuKit.Theme };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);
        root.AddChild(Window);
        var view = GetViewport().GetVisibleRect().Size;
        Window.Position = ((view - Window.Size) / 2 - new Vector2(0, 40)).Max(Vector2.Zero).Floor();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Window.Visible || !Keybinds.Matches(e, GameAction.Menu)) return;
        Window.Close();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The usual wiring: book events from the client, actions back to it.</summary>
    public static BookUi ForClient(GameClient client)
    {
        var ui = new BookUi
        {
            Send = make => { try { client.SendAction(make); } catch (InvalidOperationException) { /* not connected */ } },
            Me = () => client.Inventory.PlayerGuid,
            NameOf = guid => client.Objects.TryGetValue(guid, out var o) ? o.Name : null,
            IsCarried = client.Inventory.IsCarried,
        };
        client.UnhandledMessage += m =>
        {
            if (m.Opcode != Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                uint type = (uint)GameEventHeader.Read(ref r).Type;
                if (!BookState.Handles(type)) return;
                var bytes = r.Rest.ToArray();
                Callable.From(() =>
                {
                    var rr = new AcClient.Core.Net.PacketReader(bytes);
                    try { ui.State.Apply(type, ref rr); }
                    catch (System.IO.EndOfStreamException) { GD.PushWarning($"Book event 0x{type:X4} was shorter than expected."); }
                }).CallDeferred();
            }
            catch (System.IO.EndOfStreamException) { }
        };
        return ui;
    }
}
