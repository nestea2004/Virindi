using AcClient.Core.Automation;
using AcClient.Core.Messages;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>What the plugins can see and do here: the game through <see cref="IBotHost"/>, and the screen's own parts.</summary>
public sealed class RynthGame(IBotHost host)
{
    public IBotHost Host { get; } = host;
    /// <summary>Shows a line in the chat window (text, chat type).</summary>
    public Action<string, ChatMessageType>? Write { get; init; }
    /// <summary>Runs a line as if the player typed it.</summary>
    public Action<string>? Command { get; init; }
    public Action<string>? Log { get; init; }
    /// <summary>Runs something on the game thread: plugins may call from threads of their own.</summary>
    public Action<Action> Post { get; init; } = a => a();
    public Func<string>? Account { get; init; }
}
