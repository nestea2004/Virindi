using System.Diagnostics;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi;

/// <summary>
/// Where the main thread's time goes: the heavier parts of a frame wrap their work in
/// <see cref="Time"/>, and the frame rate counter reads the totals. When the game gets slow it writes
/// a line about it to user://slow-frames.log (times and counts only, no names). Main thread only.
/// </summary>
public static class FrameWatch
{
    /// <summary>Below this many frames a second a line is written.</summary>
    public const double SlowFps = 25;
    private const int MostLines = 400;
    private const string LogPath = "user://slow-frames.log";

    private static readonly Dictionary<string, long> _spent = new();
    private static int _lines;
    private static long _allocated = GC.GetTotalAllocatedBytes();
    private static TimeSpan _paused = GC.GetTotalPauseDuration();

    // Start a fresh sampling window when the world HUD opens. Town preview work otherwise
    // gets divided by just the first few world frames.
    public static void BeginSession()
    {
        _spent.Clear();
        _allocated = GC.GetTotalAllocatedBytes();
        _paused = GC.GetTotalPauseDuration();
        _lines = 0;
        _seconds = _sampleTime = 0;
        _sampleFrames = 0;
        _sampleParts.Clear();
    }

    private static double _seconds, _sampleTime;
    private static int _sampleFrames;
    private static readonly Dictionary<string, double> _sampleParts = new(); // milliseconds over the sample's frames

    private static void SampleSession(int frames, double seconds, List<(string Name, double Ms)> parts)
    {
        foreach (var (name, ms) in parts) _sampleParts[name] = _sampleParts.GetValueOrDefault(name) + ms * frames;
        _seconds += seconds;
        _sampleTime += seconds;
        _sampleFrames += frames;
        if (_sampleTime < (_seconds < 60 ? 5 : 60)) return;
        const string path = "user://session-performance.log";
        using var file = FileAccess.Open(path, _seconds == _sampleTime ? FileAccess.ModeFlags.Write : FileAccess.ModeFlags.ReadWrite);
        if (file != null)
        {
            file.SeekEnd();
            file.StoreLine($"{_seconds:0}s  {_sampleFrames / _sampleTime:0.0} fps  " +
                $"managed {GC.GetTotalMemory(false) / 1048576} MB  working set {System.Environment.WorkingSet / 1048576} MB  " +
                $"video {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB  " +
                $"nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}  " +
                $"draws {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}  | " +
                string.Join(", ", _sampleParts.Select(p => (Name: p.Key, Ms: p.Value / _sampleFrames)).Where(p => p.Ms >= 0.05)
                    .OrderByDescending(p => p.Ms).Select(p => $"{p.Name} {p.Ms:0.00}")) + " ms a frame");
        }
        _sampleFrames = 0;
        _sampleParts.Clear();
        _sampleTime = 0;
    }

    /// <summary>Told of every timed stretch and its milliseconds ("--login-check").</summary>
    public static Action<string, double>? Trace { get; set; }

    /// <summary>"using var _ = FrameWatch.Time("plugins")": counts the time to the end of the block under that name.</summary>
    public static Span Time(string part) => new(part);

    public readonly struct Span(string part) : IDisposable
    {
        private readonly long _from = Stopwatch.GetTimestamp();
        public void Dispose()
        {
            _spent.TryGetValue(part, out long before);
            long took = Stopwatch.GetTimestamp() - _from;
            _spent[part] = before + took;
            Trace?.Invoke(part, took * 1000.0 / Stopwatch.Frequency);
        }
    }

    /// <summary>
    /// Ends a stretch of <paramref name="frames"/> frames. Returns what took the most of a frame ("plugins 430 ms"),
    /// and, when slow, notes the whole breakdown in the log.
    /// </summary>
    public static string Take(Viewport viewport, int frames, double seconds, Func<string> where)
    {
        var view = viewport.GetViewportRid();
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(view);
        double draw = RenderingServer.ViewportGetMeasuredRenderTimeCpu(view) + RenderingServer.GetFrameSetupTimeCpu();
        var parts = _spent.Select(p => (Name: p.Key, Ms: p.Value * 1000.0 / Stopwatch.Frequency / frames))
            .Append(("graphics card", gpu)).Append(("drawing", draw))
            .Append(("physics", Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000))
            .OrderByDescending(p => p.Item2).ToList();
        // What none of these explains: work not timed here, or another program holding the processor.
        double rest = 1000 * seconds / frames - parts.Where(p => p.Item1 != "graphics card").Sum(p => p.Item2);
        if (gpu < 500 * seconds / frames) parts.Add(("other", Math.Max(0, rest)));
        _spent.Clear();
        long allocated = GC.GetTotalAllocatedBytes();
        var paused = GC.GetTotalPauseDuration();
        parts.Add(("memory clean-up", (paused - _paused).TotalMilliseconds / frames));
        SampleSession(frames, seconds, parts);
        double megabytes = (allocated - _allocated) / 1048576.0 / seconds;
        (_allocated, _paused) = (allocated, paused);

        double fps = frames / seconds;
        if (fps < SlowFps && _lines < MostLines) Write(fps, parts, megabytes, where());
        var worst = parts.MaxBy(p => p.Item2);
        return $"{worst.Item1} {worst.Item2:0} ms";
    }

    private static void Write(double fps, List<(string Name, double Ms)> parts, double megabytes, string where)
    {
        static double M(Performance.Monitor m) => Performance.GetMonitor(m);
        string line = $"{DateTime.Now:HH:mm:ss} {fps:0.0} fps, {1000 / fps:0} ms: " + string.Join(", ", parts.Select(p => $"{p.Name} {p.Ms:0.0}"))
            + $" | all scripts {M(Performance.Monitor.TimeProcess) * 1000:0.0}, draws {M(Performance.Monitor.RenderTotalDrawCallsInFrame):0}, triangles {M(Performance.Monitor.RenderTotalPrimitivesInFrame):0}"
            + $", video memory {M(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB, nodes {M(Performance.Monitor.ObjectNodeCount):0}, solid pairs {M(Performance.Monitor.Physics3DCollisionPairs):0}"
            + $", new memory {megabytes:0} MB/s | {where}";
        using var file = _lines++ == 0 ? FileAccess.Open(LogPath, FileAccess.ModeFlags.Write) : FileAccess.Open(LogPath, FileAccess.ModeFlags.ReadWrite);
        if (file is null) return;
        file.SeekEnd();
        file.StoreLine(line);
    }
}
