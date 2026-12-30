using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace AcClient.Core.Automation.VTank;

/// <summary>A way to pass a command to the player's other clients ("/ub bc").</summary>
public interface IClientLink
{
    /// <summary>Passes a command on; each further client gets it <paramref name="delay"/> later than the one before. Returns how many clients there are.</summary>
    int Send(string command, TimeSpan delay);
    /// <summary>The next command another client passed on, and how long to wait before doing it.</summary>
    bool TryReceive(out string command, out TimeSpan wait);
    /// <summary>What went wrong since last asked, or null.</summary>
    string? TakeProblem();
    /// <summary>The other clients, by the names of their links.</summary>
    IReadOnlyList<string> Others() => [];
}

/// <summary>
/// Joins the Virindi clients the same Windows user runs on this PC, by named pipes: each client listens on
/// a pipe of its own and finds the others by name. Nothing goes over the network, and both ends are opened for the
/// current user only, so Windows refuses anyone else's program. Thread-safe; commands are picked up on the game thread.
/// </summary>
public sealed class ClientLink : IClientLink, IDisposable
{
    public const string DefaultPrefix = "virindi-link-";
    public const int MaxCommand = 1000;
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);
    private const string Header = "virindi-link 1";
    private const int MaxBytes = 8192, MaxWaiting = 100, Listeners = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private readonly string _prefix;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<(string Command, TimeSpan Wait)> _received = new();
    private volatile string? _problem;

    public ClientLink(string prefix = DefaultPrefix)
    {
        _prefix = prefix;
        PipeName = $"{prefix}{Environment.ProcessId}-{Guid.NewGuid():N}";
        for (int i = 0; i < Listeners; i++) _ = Task.Run(Listen);
    }

    public string PipeName { get; }

    /// <summary>The other clients' pipes, in a steady order.</summary>
    public IReadOnlyList<string> Others()
    {
        try
        {
            return Directory.GetFiles(@"\\.\pipe\").Select(p => p[(p.LastIndexOf('\\') + 1)..])
                .Where(n => n.StartsWith(_prefix, StringComparison.Ordinal) && n != PipeName).Distinct().Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    public int Send(string command, TimeSpan delay)
    {
        if (!Valid(command)) return 0;
        var others = Others();
        for (int i = 0; i < others.Count; i++)
        {
            string name = others[i];
            var wait = TimeSpan.FromMilliseconds(Math.Min(MaxWait.TotalMilliseconds, delay.TotalMilliseconds * (i + 1)));
            _ = Task.Run(() => Deliver(name, command, wait));
        }
        return others.Count;
    }

    public bool TryReceive(out string command, out TimeSpan wait)
    {
        bool any = _received.TryDequeue(out var next);
        (command, wait) = any ? next : ("", default);
        return any;
    }

    public string? TakeProblem()
    {
        string? problem = _problem;
        if (problem is not null) _problem = null;
        return problem;
    }

    private static bool Valid(string command) =>
        command.Length is > 1 and <= MaxCommand && command[0] == '/' && !command.Any(char.IsControl);

    private async Task Deliver(string name, string command, TimeSpan wait)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(Patience);
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(limit.Token);
            string text = $"{Header}\n{(long)wait.TotalMilliseconds}\n{command}\n";
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(text), limit.Token);
            await pipe.FlushAsync(limit.Token);
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            _problem = "One of your other clients didn't take the command.";
        }
    }

    private async Task Listen()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, Listeners, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(Patience);
                var bytes = new byte[MaxBytes];
                int length = 0, read;
                while (length < bytes.Length && (read = await pipe.ReadAsync(bytes.AsMemory(length), limit.Token)) > 0) length += read;
                Take(Encoding.UTF8.GetString(bytes, 0, length));
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                // A client that went away or said nothing: listen again, without spinning if the pipe can't be made.
                try { await Task.Delay(200, _stop.Token); } catch (OperationCanceledException) { }
            }
        }
    }

    private void Take(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length != 4 || lines[0] != Header || !Valid(lines[2]) || _received.Count >= MaxWaiting) return;
        if (!long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ms)) return;
        _received.Enqueue((lines[2], TimeSpan.FromMilliseconds(Math.Min(ms, MaxWait.TotalMilliseconds))));
    }

    /// <summary>Stops listening. Not disposing the token source: a listener may still be looking at it.</summary>
    public void Dispose() => _stop.Cancel();
}
