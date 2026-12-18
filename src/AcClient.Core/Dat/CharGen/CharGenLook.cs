using AcClient.Core.World.Appearance;

namespace AcClient.Core.Dat.CharGen;

/// <summary>Indices into one gender's lists (as CharacterCreate sends them) and the shades (0..1).</summary>
public sealed record class CharGenAppearance
{
    public const uint NoHeadgear = uint.MaxValue;

    public uint Eyes { get; set; }
    public uint Nose { get; set; }
    public uint Mouth { get; set; }
    public uint HairColor { get; set; }
    public uint EyeColor { get; set; }
    public uint HairStyle { get; set; }
    public uint HeadgearStyle { get; set; } = NoHeadgear;
    /// <summary>A palette template from the gender's ClothingColors list (the value, not its index).</summary>
    public uint HeadgearColor { get; set; }
    public uint ShirtStyle { get; set; }
    public uint ShirtColor { get; set; }
    public uint PantsStyle { get; set; }
    public uint PantsColor { get; set; }
    public uint FootwearStyle { get; set; }
    public uint FootwearColor { get; set; }
    public double SkinHue { get; set; }
    public double HairHue { get; set; }
    public double HeadgearHue { get; set; }
    public double ShirtHue { get; set; }
    public double PantsHue { get; set; }
    public double FootwearHue { get; set; }

    public CharGenAppearance Copy() => this with { };
}

/// <summary>
/// Builds what a new character would look like: the body from the gender's base look, the head
/// from the hair style with eye, nose and mouth textures, the skin, hair and eye palettes, and
/// the starting clothes from their clothing tables.
/// </summary>
public static class CharGenLook
{
    public readonly record struct Result(uint Setup, ObjDesc Look);

    public static Result Build(SexOptions sex, CharGenAppearance a, Func<uint, PaletteSet?> paletteSets, Func<uint, ClothingTable?> clothing)
    {
        var parts = new Dictionary<byte, uint>();
        var textures = new List<TextureChange>();
        var palettes = new List<SubPalette>();

        void Apply(ObjDesc d)
        {
            foreach (var p in d.PartChanges) parts[p.PartIndex] = p.GfxObjId;
            textures.AddRange(d.TextureChanges);
        }

        Apply(sex.BaseLook);
        uint setup = sex.Setup;
        bool bald = false;
        if (At(sex.HairStyles, a.HairStyle) is { } hair)
        {
            Apply(hair.Look);
            bald = hair.Bald;
            if (hair.AlternateSetup != 0) setup = hair.AlternateSetup;
        }
        if (At(sex.Eyes, a.Eyes) is { } eyes) Apply(bald ? eyes.LookBald : eyes.Look);
        if (At(sex.Noses, a.Nose) is { } nose) Apply(nose.Look);
        if (At(sex.Mouths, a.Mouth) is { } mouth) Apply(mouth.Look);

        if (paletteSets(sex.SkinPaletteSet)?.ForHue(a.SkinHue) is { } skin and not 0) palettes.Add(new SubPalette(skin, 0, 24));
        if (At(sex.HairColors, a.HairColor) is { } hairSet and not 0 && paletteSets(hairSet)?.ForHue(a.HairHue) is { } hairPal and not 0)
            palettes.Add(new SubPalette(hairPal, 24, 8));
        if (At(sex.EyeColors, a.EyeColor) is { } eyePal and not 0) palettes.Add(new SubPalette(eyePal, 32, 8));

        void Wear(Gear? gear, uint color, double hue)
        {
            if (gear is null || gear.ClothingTable == 0 || clothing(gear.ClothingTable) is not { } table) return;
            if (table.BySetup.TryGetValue(setup, out var effects))
                foreach (var e in effects)
                {
                    parts[(byte)e.PartIndex] = e.Model;
                    foreach (var (old, @new) in e.Textures) textures.Add(new TextureChange((byte)e.PartIndex, old, @new));
                }
            if (table.Colors.TryGetValue(color, out var scheme))
                foreach (var sub in scheme.SubPalettes)
                {
                    uint pal = paletteSets(sub.PaletteSet)?.ForHue(hue) ?? 0;
                    if (pal == 0) continue;
                    foreach (var (offset, count) in sub.Ranges) palettes.Add(new SubPalette(pal, (byte)(offset / 8), (byte)(count / 8)));
                }
        }

        Wear(At(sex.Pants, a.PantsStyle), a.PantsColor, a.PantsHue);
        Wear(At(sex.Footwear, a.FootwearStyle), a.FootwearColor, a.FootwearHue);
        Wear(At(sex.Shirts, a.ShirtStyle), a.ShirtColor, a.ShirtHue);
        if (a.HeadgearStyle != CharGenAppearance.NoHeadgear) Wear(At(sex.Headgear, a.HeadgearStyle), a.HeadgearColor, a.HeadgearHue);

        var look = new ObjDesc
        {
            PaletteBase = sex.BasePalette,
            SubPalettes = palettes,
            TextureChanges = textures,
            PartChanges = parts.OrderBy(p => p.Key).Select(p => new AnimPartChange(p.Key, p.Value)).ToArray(),
        };
        return new Result(setup, look);
    }

    private static T? At<T>(IReadOnlyList<T> list, uint index) => index < list.Count ? list[(int)index] : default;
}
