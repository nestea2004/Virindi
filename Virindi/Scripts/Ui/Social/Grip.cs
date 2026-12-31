using Godot;

namespace Virindi.Ui.Social;

/// <summary>
/// A small drag handle for movable frames: dotted (move) or a corner (resize). Reports the mouse
/// motion while the left button is held on it.
/// </summary>
public partial class Grip : Control
{
    public enum Kind { Move, Resize }

    private readonly Kind _kind;
    private readonly Action<Vector2> _drag;
    private bool _held;

    public Grip(Kind kind, Action<Vector2> drag)
    {
        _kind = kind;
        _drag = drag;
        CustomMinimumSize = new Vector2(22, 26);
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = kind == Kind.Move ? CursorShape.Move : CursorShape.Bdiagsize;
    }

    public Grip() : this(Kind.Move, _ => { }) { }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _held = button.Pressed;
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion motion && _held && !GameSettings.Current.LockWindows)
        {
            _drag(motion.Relative);
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        var colour = Palette.PanelEdgeBright;
        if (_kind == Kind.Move)
        {
            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 3; y++)
                    DrawCircle(new Vector2(Size.X / 2 - 3 + x * 6, Size.Y / 2 - 6 + y * 6), 1.6f, colour);
        }
        else
        {
            // A corner pointing up and right, the way the frame grows.
            var a = new Vector2(Size.X - 5, 5);
            DrawLine(a, a + new Vector2(-12, 0), colour, 2);
            DrawLine(a, a + new Vector2(0, 12), colour, 2);
            DrawLine(a + new Vector2(-5, 5), a + new Vector2(-12, 12), colour, 1.5f);
        }
    }
}
