using System.Collections.Concurrent;
using AcClient.Core.Messages;
using AcClient.Core.Session;

namespace AcClient.Core.Tests.Session;

/// <summary>Tells as they arrive: one you sent yourself comes back like any other, with your own guid on it.</summary>
[Collection("Stand-in server")]
public class TellTests
{
    [Fact]
    public async Task Only_a_tell_from_yourself_is_marked_as_yours()
    {
        const uint me = 0x50000001, ann = 0x50000002;
        using var server = new CharacterDeletionTests.FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client);
        var heard = new ConcurrentQueue<ChatLine>();
        client.Chat += line => { if (line.Type == ChatMessageType.Tell) heard.Enqueue(line); };

        await server.SendAsync(Opcode.PlayerCreate, w => w.Write(me));
        foreach (var (name, guid) in new[] { ("Me", me), ("Ann", ann) })
            await server.SendAsync(Opcode.GameEvent, w => w.Write(me).Write(0u).Write((uint)GameEventType.Tell)
                .WriteString16L("hi").WriteString16L(name).Write(guid).Write(me).Write((uint)ChatMessageType.Tell).Write(0u));
        for (int i = 0; i < 50 && heard.Count < 2; i++) await Task.Delay(50);

        Assert.Equal([("Me", "hi", true), ("Ann", "hi", false)], heard.Select(l => (l.Sender, l.Text, l.ToSelf)));
    }
}
