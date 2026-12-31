using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AcClient.Core.Messages;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Tests.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Plugins;

/// <summary>
/// A plugin in RynthCore's shape, in this very DLL: the tests load the DLL a second time as a plugin, so
/// it runs in a load context of its own and is reached only through its exports, as a real one is.
/// </summary>
public static unsafe class EchoPlugin
{
    private static RynthApiTable _api;
    private static readonly List<string> Seen = new();
    private static IntPtr _report;
    private static readonly IntPtr PluginName = Marshal.StringToHGlobalAnsi("Echo"), PluginVersion = Marshal.StringToHGlobalAnsi("1.2");

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginName", CallConvs = [typeof(CallConvCdecl)])] private static IntPtr Name() => PluginName;
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginVersion", CallConvs = [typeof(CallConvCdecl)])] private static IntPtr Version() => PluginVersion;
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginInit", CallConvs = [typeof(CallConvCdecl)])] private static int Init(RynthApiTable* api) { _api = *api; return 0; }
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnLoginComplete", CallConvs = [typeof(CallConvCdecl)])] private static void Login() => Seen.Add("login");
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnCreateObject", CallConvs = [typeof(CallConvCdecl)])] private static void Create(uint id) => Seen.Add($"create {id:X}");
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnUpdateHealth", CallConvs = [typeof(CallConvCdecl)])] private static void Health(uint id, float f, uint now, uint max) => Seen.Add($"health {id:X} {f * 100:0}");

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnChatWindowText", CallConvs = [typeof(CallConvCdecl)])]
    private static void Chat(IntPtr text, int type, IntPtr eat)
    {
        string t = Marshal.PtrToStringUni(text)!;
        Seen.Add($"chat {type} {t}");
        if (t.Contains("hide me")) Marshal.WriteInt32(eat, 1);
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnChatBarEnter", CallConvs = [typeof(CallConvCdecl)])]
    private static void Typed(IntPtr text, IntPtr eat)
    {
        if (Marshal.PtrToStringUni(text) == "/listen") Listen();
        if (Marshal.PtrToStringUni(text) != "/echo") return;
        Marshal.WriteInt32(eat, 1);
        fixed (char* c = "[Echo] here") ((delegate* unmanaged[Cdecl]<IntPtr, int, int>)_api.WriteToChatFn)((IntPtr)c, 5);
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnKillNotification", CallConvs = [typeof(CallConvCdecl)])]
    private static void Killed(IntPtr text)
    {
        uint me = ((delegate* unmanaged[Cdecl]<uint>)_api.GetPlayerIdFn)();
        long xp = -1, luminance = -1, other = -1;
        var ask = (delegate* unmanaged[Cdecl]<uint, uint, long*, int>)_api.GetObjectQuadPropertyFn;
        ask(me, 1, &xp);
        ask(me, 6, &luminance);
        Seen.Add($"kill {Marshal.PtrToStringUni(text)} xp={xp} lum={luminance} other={ask(me, 9005, &other)}");
    }

    /// <summary>Sends two bytes as its windows, from its own turn.</summary>
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginTick", CallConvs = [typeof(CallConvCdecl)])]
    private static void Tick() => Seen.Add("tick " + Draw());

    [UnmanagedCallersOnly(EntryPoint = "EchoDraw", CallConvs = [typeof(CallConvCdecl)])]
    private static int DrawNow() => Draw();

    private static int Draw()
    {
        byte* two = stackalloc byte[2] { 7, 8 };
        return ((delegate* unmanaged[Cdecl]<byte*, int, int>)_api.UiSubmitFn)(two, 2);
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnEnchantmentAdded", CallConvs = [typeof(CallConvCdecl)])]
    private static void SpellOn(uint spell, double seconds) => Seen.Add($"on {spell}");
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnEnchantmentRemoved", CallConvs = [typeof(CallConvCdecl)])]
    private static void SpellOff(uint spell) => Seen.Add($"off {spell}");

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnServerMessage", CallConvs = [typeof(CallConvCdecl)])]
    private static void Message(uint opcode, byte* body, int length) => Seen.Add($"message {opcode:X} {length}");
    private static void Listen() { uint e = 0x02EB; ((delegate* unmanaged[Cdecl]<uint*, int, uint*, int, int>)_api.SetServerMessageInterestFn)(null, 0, &e, 1); }
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnBusyCountIncremented", CallConvs = [typeof(CallConvCdecl)])]
    private static void Busy() => Seen.Add("busy");
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnBusyCountDecremented", CallConvs = [typeof(CallConvCdecl)])]
    private static void Free() => Seen.Add("free");

    /// <summary>The table it was given, for tests that call it directly.</summary>
    [UnmanagedCallersOnly(EntryPoint = "EchoTable", CallConvs = [typeof(CallConvCdecl)])]
    private static void Table(RynthApiTable* to) => *to = _api;

    /// <summary>Asks the client about an object and reports everything seen so far.</summary>
    [UnmanagedCallersOnly(EntryPoint = "EchoReport", CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr Report(uint id)
    {
        uint cell; float x, y, z; int burden = -1, missing = -1;
        int placed = ((delegate* unmanaged[Cdecl]<uint, uint*, float*, float*, float*, int>)_api.GetObjectPositionFn)(id, &cell, &x, &y, &z);
        ((delegate* unmanaged[Cdecl]<uint, uint, int*, int>)_api.GetObjectIntPropertyFn)(id, 5, &burden);
        int none = ((delegate* unmanaged[Cdecl]<uint, uint, int*, int>)_api.GetObjectIntPropertyFn)(id, 9999, &missing);
        string? name = Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)_api.GetObjectNameFn)(id));
        uint me = ((delegate* unmanaged[Cdecl]<uint>)_api.GetPlayerIdFn)();
        Seen.Add($"ask {name} placed={placed} {cell:X8} {x} {y} {z} burden={burden} none={none} me={me:X}");
        _report = Marshal.StringToHGlobalAnsi(string.Join("|", Seen));
        return _report;
    }
}

[Collection("Rynth")] // one game at a time: the calls are static
public unsafe class RynthPluginsTests
{
    private static string Report(RynthPlugin p, uint id) =>
        Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)p.Export("EchoReport"))(id))!;

    [Fact]
    public void Staged_login_preserves_snapshot_order_and_keeps_started_plugins_ticking()
    {
        var host = new FakeBotHost();
        host.Add(new WorldObject(FakeBotHost.Me) { Name = "Me" });
        var events = new List<string>();
        using var plugins = new RynthPlugins(new RynthGame(host)) { Trace = (label, _) => events.Add(label) };
        // Load first with warm-up off so both plugins are immediately eligible, in order.
        var first = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        var second = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        bool previous = WarmUp.Enabled;
        try
        {
            WarmUp.Enabled = true;
            Assert.True(plugins.StartupPending);
            plugins.Tick();
            Assert.Equal(["- Echo login", "- Echo objects"], events);
            Assert.True(plugins.StartingPlugin);
            events.Clear();
            plugins.Tick();
            Assert.Equal(["- Echo tick"], events);
            events.Clear();
            plugins.Tick();
            Assert.Equal(["- Echo login", "- Echo objects", "- Echo tick"], events);
            events.Clear();
            plugins.Tick();
            Assert.Equal(["- Echo tick", "- Echo tick"], events);
            Assert.StartsWith("login|create 50000001|tick ", Report(first, FakeBotHost.Me));
            Assert.StartsWith("login|create 50000001|tick ", Report(second, FakeBotHost.Me));
            plugins.Tick();
            Assert.False(plugins.StartingPlugin);
            Assert.False(plugins.StartupPending);
        }
        finally { WarmUp.Enabled = previous; }
    }

    [Fact]
    public void A_plugin_sees_the_game_and_speaks()
    {
        var host = new FakeBotHost();
        var shown = new List<string>();
        host.Add(new WorldObject(FakeBotHost.Me) { Name = "Me" });
        using var plugins = new RynthPlugins(new RynthGame(host) { Write = (t, type) => shown.Add($"{type} {t}") });
        var echo = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        Assert.Null(echo.Problem);
        Assert.Equal(("Echo", "1.2"), (echo.Name, echo.Version));
        plugins.Tick();

        var sword = new WorldObject(0x80000123) { Name = "Épée", Position = new Position(0x01250104, new(1.5f, -2, 3), System.Numerics.Quaternion.Identity) };
        sword.Details.Burden = 350;
        host.Add(sword);
        host.RaiseHealth(0x80000123, 0.5f);
        Assert.False(plugins.ChatShown("Bob says, \"hi\"", ChatMessageType.Speech));
        Assert.True(plugins.ChatShown("hide me", ChatMessageType.System));
        Assert.True(plugins.ChatTyped("/echo"));
        Assert.False(plugins.ChatTyped("/other"));
        Assert.Equal(["System [Echo] here"], shown);

        string[] seen = Report(echo, 0x80000123).Split('|').Where(s => !s.StartsWith("tick")).ToArray();
        Assert.Equal(["login", "create 50000001", "create 80000123", "health 80000123 50", "chat 2 Bob says, \"hi\"", "chat 5 hide me",
            "ask Épée placed=1 01250104 1.5 -2 3 burden=350 none=0 me=50000001"], seen);
        Assert.Contains("placed=0", Report(echo, 0x99)); // an object nobody knows
    }

    [Fact]
    public void A_kill_and_the_players_own_experience_reach_a_plugin()
    {
        var host = new FakeBotHost();
        host.Add(new WorldObject(FakeBotHost.Me) { Name = "Me" });
        host.ExprCharacter.SetPropertyInt64(1, 123_456_789_012);
        host.ExprCharacter.SetPropertyInt64(6, 1500);
        using var plugins = new RynthPlugins(new RynthGame(host));
        var echo = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        Assert.Null(echo.Problem);
        plugins.Killed("You killed Drudge Prowler!");
        string seen = Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)echo.Export("EchoReport"))(FakeBotHost.Me))!;
        Assert.Contains("kill You killed Drudge Prowler! xp=123456789012 lum=1500 other=0", seen);
    }

    private sealed class Windows : IRynthWindows
    {
        public readonly List<string> Got = new();
        public int Submit(string plugin, byte* data, int length) { Got.Add($"{plugin} {length} {data[0]}{data[1]}"); return 0; }
        public int Events(string plugin, byte* buffer, int capacity, int* remaining) => 0;
        public int Info(void* info) => 0;
    }

    [Fact]
    public void Windows_belong_to_the_plugin_whose_turn_it_is()
    {
        var windows = new Windows();
        using var plugins = new RynthPlugins(new RynthGame(new FakeBotHost()) { Windows = windows });
        var echo = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        plugins.Tick();
        Assert.Equal(["Echo 2 78"], windows.Got);
        Assert.Equal(-2, ((delegate* unmanaged[Cdecl]<int>)echo.Export("EchoDraw"))()); // no turn: nobody's window
    }

    private sealed class PictureWindows : IRynthWindows
    {
        public readonly List<string> Got = new();
        public int Submit(string plugin, byte* data, int length) => 0;
        public int Events(string plugin, byte* buffer, int capacity, int* remaining) => 0;
        public int Info(void* info) => 0;
        public IntPtr MakePicture(ReadOnlySpan<byte> rgba, int width, int height) { Got.Add($"{width}x{height} {rgba.Length} {rgba[^1]}"); return 7; }
        public void FreePicture(IntPtr picture) => Got.Add($"free {picture}");
    }

    [Fact]
    public void The_characters_numbers_are_answered_and_plugins_cannot_spend_them()
    {
        Assert.Equal((64, 64), (sizeof(RynthCalls.TrainingInfoNative), sizeof(RynthCalls.TrainingEntryNative)));
        var stats = new AcClient.Core.World.Character.CharacterStats { Level = 344, TotalXp = 600, UnassignedXp = 50, SkillCredits = 3 };
        stats.SetAttribute(AcClient.Core.World.Character.AttributeId.Focus, 20, 80, 5);
        stats.SetSkill(33, 40, AcClient.Core.World.Character.SkillTraining.Specialized, 9, 10, 0, 0);
        var game = new RynthGame(new FakeBotHost()) { Character = () => (stats, null, new AcClient.Core.World.CharacterSheet(), new AcClient.Core.World.Combat.EnchantmentRegistry()) };
        RynthCalls.Attach(game);
        try
        {
            var t = RynthCalls.Table(IntPtr.Zero);
            var ask = (delegate* unmanaged[Cdecl]<RynthCalls.TrainingInfoNative*, RynthCalls.TrainingEntryNative*, int, int>)t.GetTrainingInfoFn;
            var info = new RynthCalls.TrainingInfoNative { Size = 64 };
            var entries = stackalloc RynthCalls.TrainingEntryNative[16];
            Assert.Equal(0, ask(&info, entries, 16)); // before the character is known
            Assert.Equal(0u, info.Flags & 8);
            stats.Loaded = true;
            info.Size = 64;
            Assert.Equal(10, ask(&info, entries, 16)); // 6 attributes, 3 vitals, a skill
            Assert.Equal((8u, 344, 600L, 50L, 3), (info.Flags & 8, info.Level, info.TotalXp, info.UnassignedXp, info.SkillCredits));
            Assert.Equal((1u, 5u, 100, 100), (entries[4].Kind, entries[4].Stype, entries[4].Base, entries[4].Buffed));
            Assert.Equal((3u, 33u, 3u, 50, -1L), (entries[9].Kind, entries[9].Stype, entries[9].Class, entries[9].Base, entries[9].CostOne));
            uint before = info.Version;
            Assert.Equal(10, ask(&info, null, 0));
            Assert.Equal(before, info.Version);
            stats.UnassignedXp = 51;
            ask(&info, null, 0);
            Assert.NotEqual(before, info.Version);
            long sent = 9;
            Assert.Equal(0, ((delegate* unmanaged[Cdecl]<uint, uint, uint, long, long*, int>)t.RaiseFn)(1, 5, 1, 0, &sent));
            Assert.Equal(0, sent);
            Assert.Equal(0, ((delegate* unmanaged[Cdecl]<uint, int, int>)t.TrainSkillFn)(33, 0));
        }
        finally { RynthCalls.Detach(game); }
    }

    [Fact]
    public void Bodies_options_and_a_plugins_own_pictures_are_answered()
    {
        var host = new FakeBotHost();
        host.Add(new WorldObject(0x80000001) { Name = "Big one", SetupId = 0x02000001, Scale = 2f });
        host.Add(new WorldObject(0x80000002) { Name = "One part", SetupId = 0x01000001 });
        (uint, uint)? options = null;
        var windows = new PictureWindows();
        var game = new RynthGame(host)
        {
            Windows = windows, Options = () => options,
            Body = o => o.SetupId >> 24 == 0x02 ? (1.5f * o.Scale, 0.4f * o.Scale) : null,
        };
        RynthCalls.Attach(game);
        try
        {
            var t = RynthCalls.Table(IntPtr.Zero);
            Assert.Equal(105u, t.Version);
            var body = (delegate* unmanaged[Cdecl]<uint, uint*, float*, float*, int>)t.GetObjectBodyFn;
            uint setup = 0, one = 0, two = 0; float height = 0, radius = 0;
            Assert.Equal(1, body(0x80000001, &setup, &height, &radius));
            Assert.Equal((0x02000001u, 3f, 0.8f), (setup, height, radius));
            Assert.Equal(0, body(0x80000002, &setup, &height, &radius));
            Assert.Equal(0, body(0x99, &setup, &height, &radius));

            var asked = (delegate* unmanaged[Cdecl]<uint*, uint*, int>)t.GetCharacterOptionsFn;
            Assert.Equal(0, asked(&one, &two)); // before login
            options = (0x1234, 0x10000);
            Assert.Equal(1, asked(&one, &two));
            Assert.Equal((0x1234u, 0x10000u), (one, two));

            var make = (delegate* unmanaged[Cdecl]<byte*, int, int, IntPtr>)t.CreateTextureFn;
            byte* pixels = stackalloc byte[2 * 3 * 4];
            pixels[23] = 9;
            Assert.Equal(7, make(pixels, 2, 3));
            Assert.Equal(0, make(null, 2, 3));
            Assert.Equal(0, make(pixels, 0, 3));
            Assert.Equal(0, make(pixels, 4096, 4096)); // over 16 MB
            ((delegate* unmanaged[Cdecl]<IntPtr, void>)t.ReleaseTextureFn)(7);
            Assert.Equal(["2x3 24 9", "free 7"], windows.Got);
        }
        finally { RynthCalls.Detach(game); }
    }

    [Fact]
    public void Spells_coming_and_going_are_told_but_not_those_already_on()
    {
        static Enchantment Spell(ushort id) => new(id, 1, 5, 100, 0, 1800, 0, Enchantment.BeneficialFlag, 1, 10, 0);
        var host = new FakeBotHost();
        host.Enchantments.Update(Spell(11));
        using var plugins = new RynthPlugins(new RynthGame(host));
        var echo = plugins.Load(typeof(EchoPlugin).Assembly.Location);
        plugins.Tick();
        host.Enchantments.Update(Spell(22));
        plugins.Tick();
        plugins.Tick();
        host.Enchantments.Remove(11, 1);
        plugins.Tick();
        Assert.Equal(["on 22", "off 11"], Report(echo, 0x99).Split('|').Where(s => s.StartsWith("on ") || s.StartsWith("off ")));
    }

    [Fact]
    public void Files_that_cannot_run_here_say_why()
    {
        string dir = Directory.CreateTempSubdirectory("rynth").FullName;
        try
        {
            string ai = Path.Combine(dir, "RynthCore.Plugin.RynthAi.dll"), junk = Path.Combine(dir, "sub", "RynthCore.Plugin.Junk.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(junk)!);
            File.Copy(typeof(EchoPlugin).Assembly.Location, ai);
            File.WriteAllText(junk, "not a dll");
            using var plugins = new RynthPlugins(new RynthGame(new FakeBotHost()));
            plugins.LoadFolder(dir);
            Assert.Equal(2, plugins.All.Count);
            Assert.All(plugins.All, p => Assert.False(p.Running));
            Assert.Contains("memory", plugins.All[0].Problem);
            plugins.Tick(); // nothing running: nothing happens
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData(ChatMessageType.Speech, "Bob", null, "Bob says, \"hi\"")]
    [InlineData(ChatMessageType.Tell, "Bob", "Tell", "Bob tells you, \"hi\"")]
    [InlineData(ChatMessageType.Emote, "Bob", null, "Bob hi")]
    [InlineData(ChatMessageType.Channel, "Bob", "Trade", "[Trade] Bob says, \"hi\"")]
    [InlineData(ChatMessageType.System, "", null, "hi")]
    public void Chat_is_worded_as_the_original_client_does(ChatMessageType type, string sender, string? channel, string expected) =>
        Assert.Equal(expected, RynthPlugins.Wording(new ChatLine(type, sender, "hi", channel)));

    [Fact]
    public void A_tell_to_yourself_is_a_thought() =>
        Assert.Equal("You think, \"hi\"", RynthPlugins.Wording(new ChatLine(ChatMessageType.Tell, "Me", "hi", "Tell") { ToSelf = true }));

    /// <summary>The real RynthChat, when RYNTH_PLUGINS names a folder of 64-bit builds: it checks the table against RynthCore's own.</summary>
    [Fact]
    public void RynthChat_runs()
    {
        if (Environment.GetEnvironmentVariable("RYNTH_PLUGINS") is not { Length: > 0 } folder) return;
        var host = new FakeBotHost();
        host.Add(new WorldObject(FakeBotHost.Me) { Name = "Me" });
        var typed = new List<string>();
        var log = new List<string>();
        using var plugins = new RynthPlugins(new RynthGame(host) { Command = typed.Add, Log = log.Add });
        plugins.LoadFolder(folder);
        var chat = Assert.Single(plugins.All, p => p.Name == "RynthChat");
        Assert.Null(chat.Problem);
        plugins.Tick();
        plugins.ChatShown("Bob says, \"hi\"", ChatMessageType.Speech);
        string json = Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<ulong, IntPtr>)chat.Export("RynthChatGetScrollbackJson"))(0))!;
        Assert.Contains("\"sender\":\"Bob\"", json);
        IntPtr line = Marshal.StringToHGlobalAnsi("hello there");
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)chat.Export("RynthChatSendLine"))(line);
        Marshal.FreeHGlobal(line);
        Assert.Equal(["hello there"], typed);
        Assert.Contains("[RynthChat] Login complete.", log);
    }
}
