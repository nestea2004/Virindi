using System.Reflection;
using AcClient.Core.Diagnostics;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using Godot;

namespace Virindi;

/// <summary>
/// "/bug what went wrong": writes what is needed to look into it (version, machine, settings, place,
/// target, frame rate, the ends of the logs) to one text file in Documents\Virindi\Bug Reports, with a
/// picture of the screen beside it, and shows them in the file manager. Nothing is sent anywhere. The
/// login, the Windows user name and what people said are left out of the text. Main thread only.
/// </summary>
public sealed class BugReporter(GameClient client)
{
    private const int GameMessages = 60, LogLines = 250;
    /// <summary>Every login used since the game started: the log may still name an earlier one.</summary>
    public static HashSet<string> Logins { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Where reports go. A check with a folder of its own does not have it opened.</summary>
    public static string Folder { get; set; } = BugReport.DefaultFolder;
    private readonly Queue<string> _messages = new();

    /// <summary>Where the character is ("@loc"), and what is known of the target ("@objinfo").</summary>
    public Func<string?>? Where { get; set; }
    public Func<string?>? Target { get; set; }
    public Func<IEnumerable<string>>? Plugins { get; set; }
    public Automation.BotDriver? LifeTank { get; set; }

    /// <summary>Remembers the game's own messages, for the next report.</summary>
    public void Note(ChatLine line)
    {
        if (!BugReport.MayInclude(line)) return;
        _messages.Enqueue($"{DateTime.Now:HH:mm:ss} {line.Text}");
        if (_messages.Count > GameMessages) _messages.Dequeue();
    }

    /// <summary>
    /// Which build this is, as test builds share a version number: the commit it was built from (the .NET SDK
    /// puts it after the "+" in the assembly's version) and the folder it runs from, by name only.
    /// </summary>
    private static string Build()
    {
        string version = typeof(BugReporter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        string commit = version.Contains('+') ? version[(version.IndexOf('+') + 1)..] : "";
        string folder = Path.GetFileName(Path.GetDirectoryName(OS.GetExecutablePath())) ?? "";
        return $"build {(commit.Length > 0 ? commit[..Math.Min(7, commit.Length)] : "unknown")}, in folder \"{folder}\"";
    }

    /// <summary>Writes a report. Returns what to tell the player.</summary>
    public string Write(string note, Viewport viewport)
    {
        var report = new BugReport()
            .Hide(client.Account, "<account>")
            .Hide(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "<home>")
            .Hide(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile).Replace('\\', '/'), "<home>")
            .Hide(System.Environment.UserName, "<user>");
        foreach (string login in Logins) report.Hide(login, "<account>");
        var now = DateTime.Now;
        report.Section("Virindi bug report", [$"What went wrong: {(note.Length > 0 ? note : "(not said)")}", $"When: {now:yyyy-MM-dd HH:mm:ss zzz}"]);
        report.Try("Client", () =>
        [
            $"{VersionInfo.Name}, Godot {Engine.GetVersionInfo()["string"]}, running for {TimeSpan.FromMilliseconds(Time.GetTicksMsec()):h\\:mm\\:ss}",
            Build(),
            $"{OS.GetName()} {OS.GetVersion()}, {OS.GetProcessorName()} ({OS.GetProcessorCount()} threads)",
            $"{RenderingServer.GetVideoAdapterName()}, driver {string.Join(' ', OS.GetVideoAdapterDriverInfo())}, {RenderingServer.GetVideoAdapterApiVersion()}",
            $"window {DisplayServer.WindowGetSize()}, screen {DisplayServer.ScreenGetSize()}",
        ]);
        report.Try("Frame rate", () =>
        [
            $"{Engine.GetFramesPerSecond():0} fps, draws {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}",
            $"video memory {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB, working set {System.Environment.WorkingSet / 1048576} MB",
        ]);
        report.Try("Game", () =>
        [
            $"server {client.Server?.Name ?? "?"}, {client.Stage}, {client.Objects.Count} objects known",
            $"character {client.Player?.Name ?? "?"}, level {client.Character.Level}",
            $"at {Where?.Invoke() ?? "nowhere in the world"}",
        ]);
        report.Try("Target", () => [Target?.Invoke() ?? "none"]);
        report.Try("LifeTank", () => LifeTank is { } tank
            ? new[] { $"{(tank.Engine.Running ? "running" : "stopped")}, {tank.Engine.State}" }.Concat(tank.Engine.LogLines.TakeLast(80).Select(l => $"{l.Time.ToLocalTime():HH:mm:ss.f} {l.Level,-7} {l.Module}: {l.Text}"))
            : []);
        report.Try("Plugins", () => Plugins?.Invoke() ?? []);
        // Numbers, switches and choices only: the text ones are folders.
        report.Try("Settings", () => typeof(GameSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsValueType && p.GetIndexParameters().Length == 0).Select(p => $"{p.Name} = {p.GetValue(GameSettings.Current)}"));
        report.Section($"The game's last {GameMessages} messages (nothing people said)", _messages);
        void Log(string title, string path, int lines) => report.Try(title, () => BugReport.Tail(ProjectSettings.GlobalizePath(path), lines));
        Log("Slow frames", "user://slow-frames.log", 40);
        Log("Performance this session", "user://session-performance.log", 40);
        Log("Effects", "user://effects.log", 40);
        string log = ProjectSettings.GlobalizePath(ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log").AsString());
        report.Try("Client log", () => BugReport.Tail(log, LogLines).Where(line => !BugReport.QuotesChat(line)));

        string path;
        try { path = report.Save(Folder, now); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"The bug report could not be written: {e.Message}"; }
        bool pictured = viewport.GetTexture().GetImage() is { } image && image.SavePng(Path.ChangeExtension(path, ".png")) == Error.Ok;
        if (Folder == BugReport.DefaultFolder) OS.ShellShowInFileManager(path);
        return $"Bug report saved: {path}" + (pictured ? ", with a picture of your screen beside it (chat and names in view are in it)." : ". The picture of the screen could not be saved.")
            + (note.Length > 0 ? "" : " Next time you can say what went wrong: /bug the door is missing");
    }
}
