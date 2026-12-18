using Godot;

namespace Virindi.Effects;

/// <summary>
/// A small diagnostic log of the effects the server asks for and what the client did with them,
/// in user://effects.log. Written line by line straight to disk (Godot's own log is buffered and
/// can lose its tail when the client closes). Restarted at each login; kept short.
/// </summary>
public static class EffectLog
{
    private const int MaxLines = 2000;
    private static string? _path;
    private static int _lines;

    public static void Start()
    {
        _path = ProjectSettings.GlobalizePath("user://effects.log");
        _lines = 0;
        try { System.IO.File.WriteAllText(_path, $"Effects log started {System.DateTime.Now:yyyy-MM-dd HH:mm:ss}{System.Environment.NewLine}"); }
        catch (System.Exception) { _path = null; }
    }

    public static void Write(string line)
    {
        if (_path is null || _lines++ > MaxLines) return;
        try { System.IO.File.AppendAllText(_path, $"{System.DateTime.Now:HH:mm:ss.fff} {line}{System.Environment.NewLine}"); }
        catch (System.Exception) { }
    }
}
