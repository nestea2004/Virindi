using AcClient.Core.Messages;

namespace AcClient.Core.Tests.Effects;

public class EffectMessageTests
{
    [Fact]
    public void PlayScriptId_reads_guid_and_script()
    {
        var payload = BitConverter.GetBytes(0x80001234u).Concat(BitConverter.GetBytes(0x3300067Au)).ToArray();
        var (guid, script) = WorldMessages.ReadPlayScriptId(new GameMessage(Opcode.PlayScriptId, payload));
        Assert.Equal(0x80001234u, guid);
        Assert.Equal(0x3300067Au, script);
    }

    [Fact]
    public void PlayEffect_reads_guid_type_and_intensity()
    {
        var payload = BitConverter.GetBytes(0x50000001u).Concat(BitConverter.GetBytes(0x8Au)).Concat(BitConverter.GetBytes(0.75f)).ToArray();
        var (guid, type, intensity) = WorldMessages.ReadPlayEffect(new GameMessage(Opcode.PlayEffect, payload));
        Assert.Equal(0x50000001u, guid);
        Assert.Equal(0x8Au, type);
        Assert.Equal(0.75f, intensity);
    }
}
