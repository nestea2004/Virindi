using AcClient.Core.World.Character;
using Xunit;

namespace AcClient.Core.Tests.Character;

public class CharacterOptionsTests
{
    [Theory] // number, word and flag as ACE has them
    [InlineData(CharacterOption.IgnoreFellowshipRequests, 0x02u, 1, 0x8u)]
    [InlineData(CharacterOption.AcceptCorpseLooting, 0x10u, 1, 0x80000u)]
    [InlineData(CharacterOption.AskBeforeCrafting, 0x1Au, 1, 0x80000000u)]
    [InlineData(CharacterOption.ShowHelm, 0x2Fu, 2, 0x100000u)]
    [InlineData(CharacterOption.LeadMissileTargets, 0x2Au, 2, 0x8000u)]
    [InlineData(CharacterOption.ListenToRoleplayChat, 0x26u, 2, 0x800u)]
    [InlineData(CharacterOption.ListenToSocietyChat, 0x2Eu, 2, 0x80000u)]
    [InlineData(CharacterOption.ListenToAllegianceChat, 0x1Bu, 1, 0x40000000u)]
    [InlineData(CharacterOption.HideHouseBarriers, 0x16u, 1, 0x02000000u)]
    public void An_option_has_its_number_and_one_flag(CharacterOption option, uint number, int word, uint flag)
    {
        Assert.Equal(number, (uint)option);
        var (one, two) = CharacterOptions.With(option, true, 0, 0);
        Assert.Equal((word == 1 ? flag : 0, word == 2 ? flag : 0), (one!.Value, two!.Value));
        Assert.True(CharacterOptions.Read(option, one, two));
        Assert.Equal((0u, 0u), CharacterOptions.With(option, false, one, two));
    }

    [Fact]
    public void Every_option_has_a_flag_of_its_own()
    {
        var seen = new HashSet<(uint?, uint?)>();
        foreach (var option in Enum.GetValues<CharacterOption>()) Assert.True(seen.Add(CharacterOptions.With(option, true, 0, 0)), option.ToString());
    }

    [Fact]
    public void A_new_character_hears_General_but_not_Roleplay_or_Society()
    {
        const uint aceDefault = 0x00948700; // HearGeneral, Trade, LFG, LeadMissileTargets, ConfirmVolatileRareUse, ShowHelm, ShowCloak
        bool? Hears(string room) => CharacterOptions.Read(CharacterOptions.ListenOption(room)!.Value, 0, aceDefault);
        Assert.True(Hears("General") & Hears("Trade") & Hears("LFG"));
        Assert.False(Hears("Roleplay") | Hears("Society"));
        Assert.Null(CharacterOptions.ListenOption("Olthoi"));
    }

    [Fact]
    public void A_word_that_never_came_stays_unknown()
    {
        Assert.Null(CharacterOptions.Read(CharacterOption.ShowHelm, 0xFFFFFFFF, null));
        Assert.Equal((5u, null), CharacterOptions.With(CharacterOption.ShowHelm, true, 5u, null));
        Assert.Null(CharacterOptions.Read(CharacterOption.AutoTarget, null, 0));
    }
}
