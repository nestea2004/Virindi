using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui;

/// <summary>
/// The server's pop-up messages (a welcome, a quest's words), each in a window with OK, one after
/// another. The world goes on around it: only the window itself takes clicks. Enter or Escape
/// closes it too. The text also stays in chat.
/// </summary>
public partial class ServerPopups : CanvasLayer
{
    private readonly Func<string?> _next;
    private readonly Func<bool> _ready;
    private QuestionWindow? _shown;

    /// <param name="next">Takes the next message, null when there is none.</param>
    /// <param name="ready">False while the world can't be seen (a portal).</param>
    public ServerPopups(Func<string?> next, Func<bool> ready)
    {
        _next = next;
        _ready = ready;
        Name = "ServerPopups";
        Layer = 5; // over the windows
    }

    public override void _Process(double delta)
    {
        if (_shown is not null && IsInstanceValid(_shown) && !_shown.IsQueuedForDeletion()) return;
        _shown = null;
        if (_ready() && _next() is { } text) _shown = QuestionWindow.Tell(this, text);
    }
}
