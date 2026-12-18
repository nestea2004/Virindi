using AcClient.Core;
using AcClient.Core.Messages;
using AcClient.Core.Session;

// acclient-cli: logs into an ACE server, enters the world and relays chat.
//   acclient-cli --host your.server.address [--port 9000] [--account NAME] [--character NAME] [--verbose]
// The password is always read from a hidden prompt, never from the command line.

var options = CliOptions.Parse(args);
if (options is null)
{
    Console.WriteLine("usage: acclient-cli --host <server> [--port 9000] [--account <name>] [--character <name>] [--verbose]");
    return 2;
}

var log = new ConsoleLog(options.Verbose);
string account = options.Account ?? Prompt("Account: ");
string password = ReadPassword("Password: ");

// Declared before the client so it outlives it: disposing the client raises Disconnected, which cancels this.
using var quit = new CancellationTokenSource();
await using var client = new GameClient(log);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Cancel(); };

client.Chat += line => log.Chat(line);
client.Disconnected += reason => { log.Info($"Disconnected: {reason}"); quit.Cancel(); };
if (options.Verbose)
    client.UnhandledMessage += m => log.Debug($"   (unhandled {m})");

try
{
    var list = await client.LoginAsync(options.Host, options.Port, account, password, quit.Token);
    password = "";

    if (list.Characters.Count == 0)
    {
        log.Info("This account has no characters. Create one with the retail client first.");
        return 1;
    }

    log.Info($"Characters on {client.Server?.Name ?? options.Host}:");
    for (int i = 0; i < list.Characters.Count; i++)
    {
        var c = list.Characters[i];
        Console.WriteLine($"  {i + 1}. {c.Name}{(c.PendingDeletion ? "  (pending deletion)" : "")}");
    }

    var chosen = PickCharacter(list, options.Character);
    log.Info($"Entering the world as {chosen.Name}...");
    uint guid = await client.EnterWorldAsync(chosen.Id, quit.Token);
    log.Info($"In world (guid 0x{guid:X8}). Type to talk; /t <name>, <message> to tell; /quit to leave.");

    await ChatLoopAsync(client, quit.Token);
}
catch (OperationCanceledException) { }
catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
{
    log.Error(ex.Message);
    return 1;
}

client.Disconnect();
log.Info($"Bye. ({client.ObjectsSeen} objects were created around you.)");
return 0;

// ---------------------------------------------------------------------- helpers

static async Task ChatLoopAsync(GameClient client, CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        string? line = await Task.Run(Console.ReadLine, ct).WaitAsync(ct);
        if (line is null || line.Trim() is "/quit" or "/exit") return;
        if (string.IsNullOrWhiteSpace(line)) continue;

        if (line.StartsWith("/t ", StringComparison.OrdinalIgnoreCase) && line.IndexOf(',') is int comma and > 3)
            client.Tell(line[3..comma].Trim(), line[(comma + 1)..].Trim());
        else
            client.Say(line); // '@' commands go to the server as typed
    }
}

static CharacterEntry PickCharacter(CharacterList list, string? wanted)
{
    if (wanted is not null)
        return list.Characters.FirstOrDefault(c => c.Name.TrimStart('+').Equals(wanted.TrimStart('+'), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No character named {wanted} on this account.");

    while (true)
    {
        string answer = Prompt($"Pick a character [1-{list.Characters.Count}]: ");
        if (int.TryParse(answer, out int n) && n >= 1 && n <= list.Characters.Count)
            return list.Characters[n - 1];
    }
}

static string Prompt(string label)
{
    Console.Write(label);
    return Console.ReadLine()?.Trim() ?? "";
}

static string ReadPassword(string label)
{
    Console.Write(label);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";

    var chars = new System.Text.StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (chars.Length > 0) chars.Length--; continue; }
        if (!char.IsControl(key.KeyChar)) chars.Append(key.KeyChar);
    }
    Console.WriteLine();
    return chars.ToString();
}

sealed record CliOptions(string Host, int Port, string? Account, string? Character, bool Verbose)
{
    public static CliOptions? Parse(string[] args)
    {
        string? host = null, account = null, character = null;
        int port = 9000;
        bool verbose = false;
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--host": host = Next(); break;
                case "--port": if (!int.TryParse(Next(), out port)) return null; break;
                case "--account": account = Next(); break;
                case "--character": character = Next(); break;
                case "--verbose" or "-v": verbose = true; break;
                default: return null;
            }
        }
        return host is null ? null : new CliOptions(host, port, account, character, verbose);
    }
}

sealed class ConsoleLog(bool verbose) : IClientLog
{
    private readonly object _lock = new();

    public void Debug(string message) { if (verbose) Write(ConsoleColor.DarkGray, message); }
    public void Info(string message) => Write(ConsoleColor.Gray, message);
    public void Error(string message) => Write(ConsoleColor.Red, message);

    public void Chat(ChatLine line) => Write(line.Type switch
    {
        ChatMessageType.Tell or ChatMessageType.OutgoingTell => ConsoleColor.Magenta,
        ChatMessageType.Channel or ChatMessageType.Allegiance or ChatMessageType.Fellowship => ConsoleColor.Cyan,
        ChatMessageType.System or ChatMessageType.Broadcast or ChatMessageType.WorldBroadcast => ConsoleColor.Yellow,
        ChatMessageType.Combat or ChatMessageType.CombatEnemy or ChatMessageType.CombatSelf => ConsoleColor.DarkRed,
        _ => ConsoleColor.White,
    }, line.ToString());

    private void Write(ConsoleColor color, string message)
    {
        lock (_lock)
        {
            Console.ForegroundColor = color;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {message}");
            Console.ResetColor();
        }
    }
}
