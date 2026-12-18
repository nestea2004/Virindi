namespace AcClient.Core;

/// <summary>Minimal logging hook so the core stays free of any logging framework (and of Godot).</summary>
public interface IClientLog
{
    void Debug(string message);
    void Info(string message);
    void Error(string message);

    public static IClientLog Null { get; } = new NullLog();

    private sealed class NullLog : IClientLog
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Error(string message) { }
    }
}
