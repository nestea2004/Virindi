using AcClient.Core.Dat.CharGen;
using AcClient.Core.Messages;
using AcClient.Core.World.Character;

namespace AcClient.Core.Tests.Character;

public class CharGenTests(CharacterDatFixture dats) : IClassFixture<CharacterDatFixture>
{
    [Fact]
    public void CharGen_parses_real_dat()
    {
        if (dats.Portal is null) return;
        var cg = CharGenData.Load(dats.Portal)!;
        Assert.Equal(["Holtburg", "Shoushi", "Yaraq", "Sanamar"], cg.StarterAreas.Take(4).Select(a => a.Name));
        Assert.Equal(0x01ADu, cg.StarterAreas[0].Locations[0].Cell & 0xFFFF);
        Assert.Equal(["Aluvian", "Gharu'ndim", "Sho"], cg.Heritages.Take(3).Select(h => h.Name));
        var aluvian = cg.Heritages[0];
        Assert.Equal(330, aluvian.AttributeCredits);
        Assert.Equal(52, aluvian.SkillCredits);
        Assert.Equal("Holtburg", cg.StarterAreas[aluvian.PrimaryStartAreas[0]].Name);
        Assert.Equal("Yaraq", cg.StarterAreas[cg.Heritages[1].PrimaryStartAreas[0]].Name);
        Assert.Equal("Shoushi", cg.StarterAreas[cg.Heritages[2].PrimaryStartAreas[0]].Name);
        Assert.Contains(aluvian.Templates, t => t.Name == "Bow Hunter");
        var male = aluvian.Genders[0];
        Assert.Equal("Male", male.Name);
        Assert.Equal(0x02000001u, male.Setup);
        Assert.Equal("Female", aluvian.Genders[1].Name);
        Assert.Contains(male.Shirts, g => g.Name == "Tunic");
        Assert.All(male.Shirts, g => Assert.Equal(0x10u, g.ClothingTable >> 24));
        Assert.Equal(0x0Fu, male.SkinPaletteSet >> 24);
        Assert.Equal(17, male.BaseLook.PartChanges.Count);
    }

    [Fact]
    public void Look_dresses_the_body_from_the_dat()
    {
        if (dats.Portal is null) return;
        var portal = dats.Portal;
        var sex = CharGenData.Load(portal)!.Heritages[0].Genders[0];
        var skin = PaletteSet.Load(portal, sex.SkinPaletteSet)!;
        Assert.NotEmpty(skin.Palettes);
        Assert.Equal(0x04u, skin.ForHue(0.5) >> 24);
        var shirt = ClothingTable.Load(portal, sex.Shirts[0].ClothingTable)!;
        Assert.True(shirt.BySetup.ContainsKey(sex.Setup));
        Assert.True(shirt.Colors.ContainsKey(sex.ClothingColors[0]));

        var a = new CharGenAppearance { ShirtColor = sex.ClothingColors[0], PantsColor = sex.ClothingColors[1], FootwearColor = sex.ClothingColors[2], SkinHue = 0.5, HairHue = 0.5 };
        var look = CharGenLook.Build(sex, a, id => PaletteSet.Load(portal, id), id => ClothingTable.Load(portal, id));
        Assert.Equal(sex.Setup, look.Setup);
        Assert.Contains(look.Look.SubPalettes, p => p.Offset == 0 && p.Length == 24); // skin
        Assert.Contains(look.Look.SubPalettes, p => p.Offset == 32 && p.Length == 8);  // eyes
        Assert.Contains(look.Look.PartChanges, p => p.PartIndex == 16);               // head from the hair style
        Assert.NotEmpty(look.Look.TextureChanges);
    }

    [Fact]
    public void Templates_spend_exactly_the_credits()
    {
        if (dats.Portal is null) return;
        var draft = new CharGenDraft(CharGenData.Load(dats.Portal)!, SkillTable.Load(dats.Portal)!, seed: 1);
        for (int t = 0; t < draft.Heritage.Templates.Count; t++)
        {
            draft.ApplyTemplate(t);
            Assert.True(draft.SkillCreditsLeft >= 0, draft.CurrentTemplate.Name);
            Assert.Equal(0, draft.AttributesLeft);
        }
        draft.ApplyTemplate(draft.Heritage.Templates.ToList().FindIndex(t => t.Name == "Bow Hunter"));
        Assert.Equal(0, draft.SkillCreditsLeft);
        Assert.Equal(SkillAdvancement.Specialized, draft.Skill(47)); // Missile Weapons
        Assert.Equal(SkillAdvancement.Trained, draft.Skill(15));     // Magic Defense comes free
        Assert.False(draft.SetSkill(34, SkillAdvancement.Trained));  // no credits left for War Magic
        Assert.False(draft.SetSkill(15, SkillAdvancement.Untrained));
    }

    [Fact]
    public void Lowering_a_skill_goes_back_a_step_and_returns_the_credits()
    {
        if (dats.Portal is null) return;
        var draft = new CharGenDraft(CharGenData.Load(dats.Portal)!, SkillTable.Load(dats.Portal)!, seed: 7);
        draft.ApplyTemplate(draft.Heritage.Templates.ToList().FindIndex(t => t.Name == "Bow Hunter"));
        int before = draft.SkillCreditsLeft;
        const uint bow = 47, magicDefense = 15;

        Assert.False(draft.CanRaiseSkill(bow)); // already specialized
        Assert.True(draft.LowerSkill(bow));
        Assert.Equal(SkillAdvancement.Trained, draft.Skill(bow));
        Assert.Equal(before + draft.SpecializeCost(bow) - draft.TrainCost(bow), draft.SkillCreditsLeft);
        Assert.True(draft.LowerSkill(bow));
        Assert.Equal(SkillAdvancement.Untrained, draft.Skill(bow));
        Assert.Equal(before + draft.SpecializeCost(bow), draft.SkillCreditsLeft);
        Assert.False(draft.CanLowerSkill(bow));
        Assert.False(draft.LowerSkill(bow));

        Assert.True(draft.RaiseSkill(bow));
        Assert.True(draft.CanRaiseSkill(bow));
        Assert.True(draft.RaiseSkill(bow));
        Assert.Equal(before, draft.SkillCreditsLeft);

        Assert.False(draft.CanLowerSkill(magicDefense)); // free: stays trained
        Assert.False(draft.LowerSkill(magicDefense));
    }

    [Fact]
    public void Draft_sends_what_ace_checks()
    {
        if (dats.Portal is null) return;
        var draft = new CharGenDraft(CharGenData.Load(dats.Portal)!, SkillTable.Load(dats.Portal)!, seed: 7);
        draft.SetHeritage(draft.Heritages.First(h => h.Name == "Sho"));
        draft.RandomizeLook();
        draft.SetAttribute(0, 500);
        Assert.True(draft.Attribute(0) <= CharGenDraft.MaxAttribute);
        Assert.True(draft.AttributesLeft >= 0);
        Assert.NotNull(draft.Problem);
        draft.Name = "Test Sho";
        Assert.Null(draft.Problem);
        Assert.Equal("Shoushi", draft.Data.StarterAreas[(int)draft.StartArea].Name);

        var request = draft.ToRequest();
        Assert.Equal(CharacterCreateRequest.SkillCount, request.Skills.Count);
        var message = CharacterCreation.Build("acct", request);
        var r = message.Reader();
        Assert.Equal("acct", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32()); // Sho
        Assert.Equal(request.Gender, r.ReadUInt32());
        for (int i = 0; i < 14; i++) r.ReadUInt32();
        for (int i = 0; i < 6; i++) Assert.InRange(r.ReadDouble(), 0, 1);
        Assert.Equal(request.Template, r.ReadInt32());
        uint total = 0;
        for (int i = 0; i < 6; i++) total += r.ReadUInt32();
        Assert.Equal((uint)draft.AttributesSpent, total);
        r.ReadInt32(); r.ReadUInt32();
        Assert.Equal(55u, r.ReadUInt32());
        for (int i = 0; i < 55; i++) r.ReadUInt32();
        Assert.Equal("Test Sho", r.ReadString16L());
        Assert.Equal(draft.StartArea, r.ReadUInt32());
        r.ReadUInt32(); r.ReadUInt32(); r.ReadUInt32();
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void Create_response_reads_guid_and_name()
    {
        var w = new AcClient.Core.Net.PacketWriter();
        w.Write(1u).Write(0x50000012u).WriteString16L("Hero").Write(0u);
        var ok = CharacterCreation.ReadResponse(new GameMessage(CharacterCreation.ResponseOpcode, w.ToArray()));
        Assert.True(ok.Ok);
        Assert.Equal(0x50000012u, ok.Guid);
        Assert.Equal("Hero", ok.Name);
        var taken = CharacterCreation.ReadResponse(new GameMessage(CharacterCreation.ResponseOpcode, BitConverter.GetBytes(3u)));
        Assert.Equal(CharacterCreateResult.NameInUse, taken.Result);
    }
}
