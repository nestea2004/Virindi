using AcClient.Core.Dat;
using AcClient.Core.Session;
using AcClient.Core.World.Character;
using Godot;

namespace Virindi.Ui.Character;

/// <summary>
/// Hosts the <see cref="CharacterWindow"/> over the world and toggles it with C (unless
/// <see cref="IsTyping"/> says a text field has the keyboard). Starts hidden, centred.
/// </summary>
public partial class CharacterWindowLayer : CanvasLayer
{
    public CharacterWindowLayer(CharacterStats stats, CharacterData? data, CharacterCommands commands, Func<bool>? isTyping = null)
    {
        Layer = 5;
        IsTyping = isTyping;
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        Window = new CharacterWindow(stats, data, commands) { Visible = false };
        root.AddChild(Window);
    }

    /// <summary>The usual setup in the world: the client's sheet and actions, the dats' tables and icons.</summary>
    public static CharacterWindowLayer For(GameClient client, DatCollection? dats, Func<bool>? isTyping = null) =>
        new(client.Character, dats is null ? null : CharacterData.For(dats), CharacterCommands.For(client), isTyping);

    public CharacterWindow Window { get; }

    public Func<bool>? IsTyping { get; set; }

    public override void _Ready() => CallDeferred(MethodName.Centre);

    private void Centre()
    {
        var area = GetViewport().GetVisibleRect().Size;
        Window.Size = Window.GetCombinedMinimumSize();
        Window.Position = ((area - Window.Size) / 2).Max(Vector2.Zero).Floor();
    }

    public void Toggle() => Window.Toggle();

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key || IsTyping?.Invoke() == true) return;
        if (Keybinds.Matches(e, GameAction.OpenCharacter))
        {
            Toggle();
            GetViewport().SetInputAsHandled();
        }
        else if (key.Keycode == Key.Escape && Window.Visible)
        {
            Window.Visible = false;
            GetViewport().SetInputAsHandled();
        }
    }
}
