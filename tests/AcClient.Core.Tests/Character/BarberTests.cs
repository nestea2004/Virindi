using AcClient.Core.Dat.CharGen;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using AcClient.Core.Net;
using AcClient.Core.World.Appearance;
using AcClient.Core.World.Character;
using Xunit;

namespace AcClient.Core.Tests.Character;

public class BarberTests(CharacterDatFixture dats) : IClassFixture<CharacterDatFixture>
{
    [Fact]
    public void The_look_travels_as_sixteen_numbers()
    {
        var w = new PacketWriter();
        for (uint i = 1; i <= 16; i++) w.Write(i);
        var bytes = w.ToArray();
        var r = new PacketReader(bytes);
        var look = BarberLook.Read(ref r);
        Assert.Equal((1u, 2u, 3u, 4u, 11u, 14u, 15u), (look.PaletteBase, look.Head, look.Hair, look.DefaultHair, look.SkinPalette, look.Setup, look.Grounded));

        var back = new PacketWriter();
        look.Write(back);
        Assert.Equal(bytes, back.ToArray());

        // Opcode, action number, action, then the look.
        var sent = BarberMessages.Finish(7, look).Payload.ToArray();
        Assert.Equal(BarberMessages.FinishAction, BitConverter.ToUInt32(sent, sent.Length - 68));
        Assert.Equal(bytes, sent[^64..]);
    }

    /// <summary>The server's own checks (ACE's HandleActionFinishBarber): one miss and it ignores the whole request.</summary>
    private static string? Refused(CharGenData data, uint heritage, SexOptions sex, Func<uint, PaletteSet?> sets, BarberLook b)
    {
        bool oneHead = heritage is 6 or 12 or 13;
        if (b.PaletteBase != sex.BasePalette) return "palette";
        var style = sex.HairStyles.FirstOrDefault(h => h.Look.PartChanges.Any(p => p.GfxObjId == b.Head));
        if (style is null && !(oneHead && b.Head == 0)) return "head";
        if (!(oneHead && b.Hair == 0) && style?.Look.TextureChanges.Any(t => t.NewTexture == b.Hair) != true) return "hair";
        if (!(oneHead && b.DefaultHair == 0) && style?.Look.TextureChanges.Any(t => t.OldTexture == b.DefaultHair) != true) return "default hair";
        ObjDesc Eyes(EyeStrip e) => style?.Bald == true ? e.LookBald : e.Look;
        if (!sex.Eyes.Any(e => Eyes(e).TextureChanges.Any(t => t.NewTexture == b.Eyes)) || !sex.Eyes.Any(e => Eyes(e).TextureChanges.Any(t => t.OldTexture == b.DefaultEyes))) return "eyes";
        if (!sex.Noses.Any(e => e.Look.TextureChanges.Any(t => t.NewTexture == b.Nose)) || !sex.Noses.Any(e => e.Look.TextureChanges.Any(t => t.OldTexture == b.DefaultNose))) return "nose";
        if (!sex.Mouths.Any(e => e.Look.TextureChanges.Any(t => t.NewTexture == b.Mouth)) || !sex.Mouths.Any(e => e.Look.TextureChanges.Any(t => t.OldTexture == b.DefaultMouth))) return "mouth";
        if (sets(sex.SkinPaletteSet)?.Palettes.Contains(b.SkinPalette) != true) return "skin";
        if (!sex.HairColors.Any(c => sets(c)?.Palettes.Contains(b.HairPalette) == true)) return "hair colour";
        if (!sex.EyeColors.Contains(b.EyesPalette)) return "eye colour";
        uint[] bare = [0x02001A5F, 0x02001A5E, 0x02001A5D, 0x02001A5C, 0x02001A9E, 0x02001A96, 0x02001A9F, 0x02001AA2];
        if (b.Setup != sex.Setup && b.Setup != style?.AlternateSetup && !(heritage is 5 or 10 or 11 && bare.Contains(b.Setup))) return "setup";
        return null;
    }

    private sealed class Reader(CharacterDatFixture dats)
    {
        private readonly Dictionary<uint, PaletteSet?> _sets = [];
        public PaletteSet? Set(uint id) => _sets.TryGetValue(id, out var s) ? s : _sets[id] = PaletteSet.Load(dats.Portal!, id);
        public IReadOnlySet<uint>? Head(uint id) => dats.Portal!.Read(id) is { } d
            ? GfxObj.Parse(d).Surfaces.Select(s => SurfaceInfo.Parse(s, dats.Portal!.Read(s)!).TextureId).ToHashSet() : null;
    }

    [Fact]
    public void Every_choice_of_every_heritage_is_one_the_server_takes()
    {
        if (dats.Portal is null) return;
        var data = CharGenData.Load(dats.Portal)!;
        var read = new Reader(dats);
        foreach (var h in data.Heritages)
            foreach (var sex in h.Genders)
            {
                // Sat down with nothing known: the first of everything.
                var draft = new BarberDraft(h.Id, sex, new BarberLook(), read.Set, read.Head, seed: 5);
                Assert.Null(Refused(data, h.Id, sex, read.Set, draft.Build()));
                foreach (var f in Enum.GetValues<BarberFeature>())
                    for (int i = 0; i < draft.Choices(f); i++)
                    {
                        draft.Set(f, i);
                        Assert.True(Refused(data, h.Id, sex, read.Set, draft.Build()) is not { } why, $"{h.Name} {sex.Name} {f} {i}");
                    }
                for (int i = 0; i < 20; i++)
                {
                    draft.Randomize();
                    draft.SetSpecial(i % 2 == 0);
                    var look = draft.Build();
                    Assert.Null(Refused(data, h.Id, sex, read.Set, look));

                    // Sitting down with that look shows that look, and nothing to change.
                    var again = new BarberDraft(h.Id, sex, look, read.Set, read.Head);
                    Assert.Equal(look, again.Build());
                    Assert.False(again.IsChanged);
                    again.Step(BarberFeature.Skin, 1);
                    Assert.True(again.IsChanged);
                    again.Reset();
                    Assert.False(again.IsChanged);
                    Assert.Equal(sex, BarberDraft.Find(data, (int)h.Id, (int)sex.Id, look)!.Value.Sex);
                }
            }
    }

    [Fact]
    public void Undead_faces_fit_the_skull_or_the_flesh()
    {
        if (dats.Portal is null) return;
        var sex = CharGenData.Load(dats.Portal)!.Heritages.First(h => h.Id == 11).Genders[0];
        var read = new Reader(dats);
        var draft = new BarberDraft(11, sex, new BarberLook(), read.Set, read.Head);
        foreach (int style in new[] { 0, sex.HairStyles.Count - 1 })
        {
            draft.Set(BarberFeature.HairStyle, style);
            var look = draft.Build();
            var on = read.Head(look.Head)!;
            Assert.Contains(look.DefaultEyes, on);
            Assert.Contains(look.DefaultNose, on);
            Assert.Contains(look.DefaultMouth, on);
        }
    }

    [Fact]
    public void The_picture_keeps_the_clothes_and_takes_off_the_helmet()
    {
        if (dats.Portal is null) return;
        var sex = CharGenData.Load(dats.Portal)!.Heritages[0].Genders[0];
        var read = new Reader(dats);
        var draft = new BarberDraft(1, sex, new BarberLook(), read.Set, read.Head);
        var worn = new ObjDesc
        {
            PaletteBase = 0x0400007E,
            SubPalettes = [new(0x04000001, 0, 24), new(0x04000002, 24, 8), new(0x04000003, 40, 12)],
            TextureChanges = [new(16, 0x05000001, 0x05000002), new(9, 0x05000003, 0x05000004)],
            PartChanges = [new(16, 0x01000001), new(9, 0x01000002)],
        };
        var (setup, look) = draft.Dress(worn);
        var b = draft.Build();
        Assert.Equal(sex.Setup, setup);
        Assert.Equal(b.Head, Assert.Single(look.PartChanges, p => p.PartIndex == 16).GfxObjId);
        Assert.Contains(new AnimPartChange(9, 0x01000002), look.PartChanges);
        Assert.Contains(new TextureChange(9, 0x05000003, 0x05000004), look.TextureChanges);
        Assert.DoesNotContain(look.TextureChanges, t => t.OldTexture == 0x05000001);
        Assert.Contains(new TextureChange(16, b.DefaultEyes, b.Eyes), look.TextureChanges);
        Assert.Contains(new SubPalette(0x04000003, 40, 12), look.SubPalettes);
        Assert.Contains(new SubPalette(b.SkinPalette, 0, 24), look.SubPalettes);
        Assert.DoesNotContain(look.SubPalettes, p => p.PaletteId is 0x04000001 or 0x04000002);
    }
}
