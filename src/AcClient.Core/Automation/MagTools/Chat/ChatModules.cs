using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.MagTools.Chat;

/// <summary>The chat logger's settings: on or off, which channels, and how many days the page reads back.</summary>
public sealed class ChatLoggerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Also write the lines to files, so they are there after a restart (Mag-Tools' "Keep logs persistent").</summary>
    public bool Persistent { get; set; } = true;
    public LoggedChannel Channels { get; set; } = LoggedChannel.All;
    /// <summary>Days of files read back into the page when the character logs in.</summary>
    public int DaysToLoad { get; set; } = 7;
    /// <summary>Where the last Mag-Tools import came from (empty: the usual Mag-Tools folder).</summary>
    public string ImportFolder { get; set; } = "";
}

/// <summary>
/// Mag-Tools' chat logger (after Mag-Tools by Mag-nus): every line of conversation — tells,
/// local speech, emotes, fellowship, allegiance and the chat channels — kept for the chat page
/// and written to a file per day under <see cref="RootFolder"/>\&lt;character&gt;.
/// </summary>
public sealed class ChatLoggerModule : MagToolsFeature<ChatLoggerSettings>
{
    public override string Name => "ChatLogger";

    /// <summary>The folder the per-character log folders go in; set by the client (its user data folder). Null: memory only.</summary>
    public static string? RootFolder { get; set; }

    public ChatLog Log { get; } = new();

    /// <summary>The character whose log is loaded ("" before login).</summary>
    public string Character { get; private set; } = "";

    private IBotHost? _host;

    public override void Attach(BotContext ctx)
    {
        _host = ctx.Host;
        ctx.Host.Chat += line => OnChat(line, DateTime.Now);
    }

    public override void Background(BotContext ctx) => CheckCharacter(ctx.Host);

    /// <summary>Switches to the logged-in character's files when the name changes (login, or another character).</summary>
    public void CheckCharacter(IBotHost host)
    {
        string name = host.Sheet.Name;
        if (name.Length == 0 || name == Character) return;
        Character = name;
        Log.Clear();
        Log.Folder = Settings.Persistent && RootFolder is { } root ? Path.Combine(root, ChatLog.SafeName(name)) : null;
        Log.LoadRecent(DateTime.Today, Math.Max(1, Settings.DaysToLoad));
    }

    public void OnChat(ChatLine line, DateTime when)
    {
        if (!Settings.Enabled) return;
        if (_host is { } host) CheckCharacter(host);
        var channel = ChatChannels.Of(line);
        if (channel == LoggedChannel.None || (Settings.Channels & channel) == 0) return;
        Log.Folder = Settings.Persistent && RootFolder is { } root && Character.Length > 0 ? Path.Combine(root, ChatLog.SafeName(Character)) : null;
        Log.Add(LoggedChat.From(when, channel, line));
    }

    /// <summary>Reads Mag-Tools' log files from a folder (or one file) into the page (not into this logger's files). Returns the lines read.</summary>
    public int Import(string folder, string? character = null)
    {
        var lines = new List<LoggedChat>();
        foreach (var file in MagToolsChatImport.FindLogs(folder, character))
        {
            try { lines.AddRange(MagToolsChatImport.ReadFile(file)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Log.AddRange(lines);
        return lines.Count;
    }
}

/// <summary>Mag-Tools' chat filter (after Mag-Tools by Mag-nus): the chat window asks it before showing a line.</summary>
public sealed class ChatFilterModule : MagToolsFeature<ChatFilterSettings>
{
    public override string Name => "ChatFilter";

    private IBotHost? _host;

    /// <summary>Lines hidden since the client started, for the page.</summary>
    public int Hidden { get; private set; }

    public override void Attach(BotContext ctx) => _host = ctx.Host;

    /// <summary>True when the chat window should leave <paramref name="line"/> out.</summary>
    public bool Hides(ChatLine line)
    {
        if (_host is not { } host) return false;
        bool hide = ChatFilterRules.Hides(Settings, line, host.Sheet.Name, host.PlayerGuid, (name, guid) => SpeakerOf(host, name, guid));
        if (hide) Hidden++;
        return hide;
    }

    /// <summary>What kind of thing said a line: looked up by guid, else by name among the objects around.</summary>
    public static SpeakerKind SpeakerOf(IBotHost host, string name, uint? guid)
    {
        var o = guid is { } g && g != 0 ? host.Find(g) : null;
        o ??= host.Objects.FirstOrDefault(x => x.Name == name && x.IsCreature);
        if (o is null) return guid is { } id && id is >= 0x50000000 and < 0x60000000 ? SpeakerKind.Player : SpeakerKind.Unknown;
        if (o.IsPlayer) return SpeakerKind.Player;
        if ((o.DescriptionFlags & ObjectDescriptionFlags.Vendor) != 0) return SpeakerKind.Vendor;
        if ((o.DescriptionFlags & ObjectDescriptionFlags.Attackable) != 0) return SpeakerKind.Monster;
        return SpeakerKind.Npc;
    }
}

/// <summary>Mag-Tools' client options that this client can do: frame-rate limits and the chat size at login.</summary>
public sealed class MagClientSettings
{
    /// <summary>Frames per second at most (0: no limit; Mag-Tools only limits from 20 up).</summary>
    public int MaxFps { get; set; }
    /// <summary>Frames per second while the window isn't focused (0: as when focused).</summary>
    public int UnfocusedFps { get; set; }
    /// <summary>Open the chat window expanded when a character logs in.</summary>
    public bool MaximizeChatOnLogin { get; set; }
}

/// <summary>Holds <see cref="MagClientSettings"/> in the profile; the client applies them.</summary>
public sealed class MagClientModule : MagToolsFeature<MagClientSettings>
{
    public override string Name => "MagClient";

    /// <summary>The frame cap to use now (0: none), Mag-Tools' 20 fps floor applied.</summary>
    public static int FpsFor(MagClientSettings s, bool focused)
    {
        int cap = !focused && s.UnfocusedFps > 0 ? s.UnfocusedFps : s.MaxFps;
        return cap <= 0 ? 0 : Math.Max(cap, focused ? 20 : 1);
    }
}
