using AcClient.Core.Dat.Effects;
using AcClient.Core.Tests.Textures;
using Xunit;

namespace AcClient.Core.Tests.Effects;

public class SpellEffectTableTests(RetailDatFixture dats) : IClassFixture<RetailDatFixture>
{
    /// <summary>The client falls back to the character table (0x34000004) for players the server sends none for.</summary>
    [Theory]
    [InlineData(0x06u)] // an attribute raised
    [InlineData(0x0Au)]
    [InlineData(0x1Eu)]
    [InlineData(0x22u)]
    public void The_character_table_has_spell_effects_that_draw(uint type)
    {
        if (dats.Portal is null) return;
        var fx = new EffectLibrary(dats.Portal);
        foreach (float intensity in new[] { 0f, 0.5f, 1f })
        {
            uint script = fx.ResolveScript(0x34000004, type, intensity);
            Assert.NotEqual(0u, script);
            var hooks = fx.GetScript(script)!.Hooks;
            Assert.Contains(hooks, h => h.Hook is CreateParticleHook c && fx.GetEmitter(c.EmitterInfoId) is not null);
        }
    }
}
