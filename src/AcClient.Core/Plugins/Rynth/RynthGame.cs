using AcClient.Core.Automation;
using AcClient.Core.Messages;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>Windows drawn by plugins. Bytes as RynthCore lays them out; answers as RynthCore's calls give them.</summary>
public unsafe interface IRynthWindows
{
    int Submit(string plugin, byte* data, int length);
    int Events(string plugin, byte* buffer, int capacity, int* remaining);
    int Info(void* info);
}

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
    /// <summary>Where plugins draw windows of their own; null: they can't here.</summary>
    public IRynthWindows? Windows { get; set; }
}
