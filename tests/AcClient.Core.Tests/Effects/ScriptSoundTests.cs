using AcClient.Core.Dat.Effects;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Effects;

/// <summary>Spell effect scripts carry their casting sounds as sound-table hooks.</summary>
public class ScriptSoundTests(EffectDatFixture dat, ITestOutputHelper output) : IClassFixture<EffectDatFixture>
{
    [Fact]
    public void Spell_scripts_decode_their_sound_types()
    {
        if (dat.Portal is null) return;
        // The player's script table: the spell colours (skill up and down, 0x06 onwards).
        var table = PhysicsScriptTable.Parse(dat.Portal.Read(0x34000004)!);
        int withSound = 0;
        foreach (uint type in Enumerable.Range(0x06, 0x45).Select(t => (uint)t))
        {
            if (!table.Scripts.TryGetValue(type, out var list)) continue;
            var script = PhysicsScript.Parse(dat.Portal.Read(list[0].ScriptId)!);
            if (script.Hooks.Any(h => h.Hook is SoundTableHook { SoundType: > 0 })) withSound++;
        }
        output.WriteLine($"{withSound} spell scripts with a casting sound");
        Assert.True(withSound >= 60);
    }
}
