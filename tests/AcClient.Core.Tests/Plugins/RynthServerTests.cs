using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Tests.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Plugins;

/// <summary>Plugins for one server, and what RynthDefective's bar asks for.</summary>
[Collection("Rynth")] // one game at a time: the calls are static
public unsafe class RynthServerTests
{
    private const string Manifest = """
        {"schema":1,"name":"Echo","server":{"id":"dale","name":"Dale","hosts":["play.dale.example","10.0.0.5"],"worldNames":["Dale","Dale *"]}}
        """;

    [Theory]
    [InlineData("play.dale.example", "", true)]
    [InlineData("PLAY.Dale.Example.", "", true)]
    [InlineData("eu.play.dale.example", "", true)]
    [InlineData("notplay.dale.example", "", false)]
    [InlineData("10.0.0.5", "", true)]
    [InlineData("1.10.0.0.5", "", false)]
    [InlineData("127.0.0.1", "dale", true)]
    [InlineData("127.0.0.1", "Dale Test", true)]
    [InlineData("127.0.0.1", "Daleside", false)]
    [InlineData("", "", false)]
    public void A_server_is_known_by_its_address_or_name(string host, string world, bool expected)
    {
        var server = RynthServer.Parse(Encoding.UTF8.GetBytes(Manifest))!;
        Assert.Equal(("dale", "Dale"), (server.Id, server.Name));
        Assert.Equal(expected, server.Is(host, world));
    }

    [Fact]
    public void A_manifest_without_a_server_is_for_every_server()
    {
        Assert.Null(RynthServer.Parse("{\"schema\":1}"u8.ToArray()));
        Assert.Null(RynthServer.Of(typeof(EchoPlugin).Assembly.Location));
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr BeginUpdateResourceW(string file, bool clear);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool UpdateResourceW(IntPtr update, IntPtr type, string name, ushort language, byte[] data, int size);
    [DllImport("kernel32")] private static extern bool EndUpdateResourceW(IntPtr update, bool discard);

    [Fact]
    public void A_server_plugin_waits_for_its_server()
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = Directory.CreateTempSubdirectory("rynth").FullName;
        string file = Path.Combine(dir, "RynthCore.Plugin.Echo.dll");
        File.Copy(typeof(EchoPlugin).Assembly.Location, file);
        byte[] json = Encoding.UTF8.GetBytes(Manifest);
        IntPtr update = BeginUpdateResourceW(file, false);
        Assert.True(UpdateResourceW(update, 10, "RYNTH_PLUGIN_MANIFEST", 0, json, json.Length));
        Assert.True(EndUpdateResourceW(update, false));

        var host = new FakeBotHost { ExprWorldName = "" };
        string address = "play.elsewhere.example";
        using (var plugins = new RynthPlugins(new RynthGame(host) { ServerHost = () => address }))
        {
            plugins.LoadFolder(dir);
            plugins.Tick();
            Assert.Empty(plugins.All);
            Assert.Equal("Dale", Assert.Single(plugins.Elsewhere).Name);
            Assert.Null(plugins.Active);
            Assert.Equal("", State().GetProperty("active").GetString());
            // The server says its name: now it is known to be there.
            host.ExprWorldName = "Dale";
            plugins.Tick();
            Assert.Equal("dale", Assert.Single(plugins.All).Server!.Id);
            Assert.Empty(plugins.Elsewhere);
        }
        host.ExprWorldName = "";
        address = "play.dale.example";
        using (var plugins = new RynthPlugins(new RynthGame(host) { ServerHost = () => address }))
        {
            plugins.LoadFolder(dir);
            var echo = Assert.Single(plugins.All);
            Assert.True(echo.Running, echo.Problem);
        }
    }

    private static JsonElement State()
    {
        var ask = (delegate* unmanaged[Cdecl]<byte*, int, int>)RynthCalls.Table(IntPtr.Zero).GetServerStateJsonFn;
        int size = ask(null, 0);
        byte[] text = new byte[size + 1];
        fixed (byte* p = text) Assert.Equal(size, ask(p, text.Length));
        return JsonDocument.Parse(text.AsMemory(0, size)).RootElement;
    }

    [Fact]
    public void Which_server_this_is_is_told_as_RynthCore_words_it()
    {
        var dale = RynthServer.Parse(Encoding.UTF8.GetBytes(Manifest))!;
        var other = new RynthServer("hill", "Hill", [], []);
        Assert.Equal("V\thill\tHill\t0\tauto\t0\t\nV\tdale\tDale\t1\tauto\t1\tYou are connected to it\n", RynthServer.Notice([other, dale], dale));
        var state = JsonDocument.Parse(RynthServer.StateJson([other, dale], dale, "RynthDale", "h", "Dale")).RootElement;
        Assert.Equal("dale", state.GetProperty("active").GetString());
        Assert.Equal("RynthDale", state.GetProperty("activePlugin").GetString());
        Assert.Equal([false, true], state.GetProperty("servers").EnumerateArray().Select(s => s.GetProperty("active").GetBoolean()));
    }

    [Fact]
    public void Shortcuts_panels_and_picks_reach_a_plugin()
    {
        var host = new FakeBotHost { ExprWorldName = "" };
        host.Add(new WorldObject(0x80000001) { Name = "Kit" });
        var slots = new Shortcuts();
        slots.Reset([new(0, 0x80000001, 0, 0), new(4, 0, 77, 1)]);
        var did = new List<string>();
        var game = new RynthGame(host)
        {
            Shortcuts = () => slots, Shortcut = (what, slot, item) => did.Add($"{what} {slot} {item:X}"), Keys = a => a == "UseQuickSlot_1" ? "Ctrl+1" : "",
            Panel = (panel, what) => { if (what != 0) did.Add($"panel {panel} {what}"); return panel == 7 ? 0 : -1; },
        };
        RynthCalls.Attach(game);
        try
        {
            var t = RynthCalls.Table(IntPtr.Zero);
            uint* objects = stackalloc uint[18], spells = stackalloc uint[18];
            Assert.Equal(18, ((delegate* unmanaged[Cdecl]<uint*, uint*, int, int>)t.GetShortcutsFn)(objects, spells, 18));
            Assert.Equal((0x80000001u, 0u, 0u, 77u), (objects[0], spells[0], objects[4], spells[4]));
            var act = (delegate* unmanaged[Cdecl]<int, int, uint, int>)t.ShortcutActionFn;
            Assert.Equal((1, 1, 1), (act(0, 0, 0), act(1, 17, 0x80000001), act(2, 4, 0)));
            Assert.Equal((0, 0, 0), (act(0, 18, 0), act(1, 1, 0x99), act(3, 1, 0))); // no such slot, thing or act
            var panel = (delegate* unmanaged[Cdecl]<int, int, int>)t.AcPanelFn;
            Assert.Equal((0, 1, -1), (panel(7, 0), panel(7, 1), panel(8, 1)));
            Assert.Equal(["0 0 0", "1 17 80000001", "2 4 0", "panel 7 1"], did);

            byte* text = stackalloc byte[32];
            fixed (byte* name = "UseQuickSlot_1\0"u8)
                Assert.Equal(6, ((delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)t.GetActionKeysFn)(name, text, 32));
            Assert.Equal("Ctrl+1", Marshal.PtrToStringUTF8((IntPtr)text));

            // The player's own selections count; one a plugin made does not.
            uint id, how;
            var pick = (delegate* unmanaged[Cdecl]<uint*, uint*, int>)t.GetPlayerPickFn;
            host.MagSelected = 0x80000001;
            game.WatchSelection();
            Assert.Equal((1, 0x80000001u, 1u), (pick(&id, &how), id, how));
            ((delegate* unmanaged[Cdecl]<uint, int>)t.SelectItemFn)(FakeBotHost.Me);
            game.WatchSelection();
            Assert.Equal(1, pick(&id, &how));
            game.Picked(FakeBotHost.Me, 2);
            Assert.Equal((2, FakeBotHost.Me, 2u), (pick(&id, &how), id, how));
        }
        finally { RynthCalls.Detach(game); }
    }

    [Fact]
    public void Everything_known_of_an_object_comes_in_one_record()
    {
        var host = new FakeBotHost { ExprWorldName = "" };
        host.Add(new WorldObject(0x80000001) { Name = "Sword", ContainerId = FakeBotHost.Me });
        var seen = new ItemAppraisal { Guid = 0x80000001, Success = true };
        seen.Ints[28] = 300; seen.Floats[5] = 1.5; seen.Bools[2] = true; seen.Strings[16] = "Long"; seen.Spells.Add(9);
        host.RaiseAppraisal(seen);
        var game = new RynthGame(host);
        RynthCalls.Attach(game);
        try
        {
            var ask = (delegate* unmanaged[Cdecl]<uint, byte*, int, int>)RynthCalls.Table(IntPtr.Zero).GetObjectPropertiesFn;
            Assert.Equal(0, ask(0x99, null, 0));
            int size = ask(0x80000001, null, 0);
            byte[] record = new byte[size];
            fixed (byte* p = record) Assert.Equal(size, ask(0x80000001, p, size));
            using var r = new BinaryReader(new MemoryStream(record));
            Assert.Equal((0x31445052u, (ushort)1, (ushort)0x11), (r.ReadUInt32(), r.ReadUInt16(), r.ReadUInt16()));
            r.ReadInt64();
            var got = new List<string>();
            for (uint n = r.ReadUInt32(); n > 0; n--)
            {
                byte kind = r.ReadByte();
                uint key = r.ReadUInt32();
                got.Add($"{kind}:{key}=" + kind switch
                {
                    0 => r.ReadInt32(), 1 => r.ReadInt64(), 2 => r.ReadByte(), 3 => r.ReadDouble(), 4 => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16())),
                    5 or 6 => r.ReadUInt32(), _ => (object)"",
                });
            }
            Assert.Equal(size, r.BaseStream.Position);
            foreach (string want in new[] { "0:28=300", "2:2=1", $"3:5={1.5}", "4:16=Long", "4:1=Sword", "6:2=1342177281", "7:9=" }) Assert.Contains(want, got);
        }
        finally { RynthCalls.Detach(game); }
    }
}
