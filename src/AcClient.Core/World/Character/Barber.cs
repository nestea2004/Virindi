using AcClient.Core.Dat.CharGen;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Appearance;

namespace AcClient.Core.World.Character;

/// <summary>
/// A character's face, hair and colours as the barber sends and takes them: the same sixteen
/// values both ways. "Default" textures are the ones on the head that the others replace.
/// </summary>
public sealed record BarberLook
{
    public uint PaletteBase { get; init; }
    public uint Head { get; init; }
    public uint Hair { get; init; }
    public uint DefaultHair { get; init; }
    public uint Eyes { get; init; }
    public uint DefaultEyes { get; init; }
    public uint Nose { get; init; }
    public uint DefaultNose { get; init; }
    public uint Mouth { get; init; }
    public uint DefaultMouth { get; init; }
    public uint SkinPalette { get; init; }
    public uint HairPalette { get; init; }
    public uint EyesPalette { get; init; }
    public uint Setup { get; init; }
    /// <summary>1 for an Empyrean who walks; 0 for one who floats, and for everyone else.</summary>
    public uint Grounded { get; init; }
    public uint Unused { get; init; }

    public static BarberLook Read(ref PacketReader r) => new()
    {
        PaletteBase = r.ReadUInt32(), Head = r.ReadUInt32(), Hair = r.ReadUInt32(), DefaultHair = r.ReadUInt32(),
        Eyes = r.ReadUInt32(), DefaultEyes = r.ReadUInt32(), Nose = r.ReadUInt32(), DefaultNose = r.ReadUInt32(),
        Mouth = r.ReadUInt32(), DefaultMouth = r.ReadUInt32(), SkinPalette = r.ReadUInt32(), HairPalette = r.ReadUInt32(),
        EyesPalette = r.ReadUInt32(), Setup = r.ReadUInt32(), Grounded = r.ReadUInt32(), Unused = r.ReadUInt32(),
    };

    public void Write(PacketWriter w) =>
        w.Write(PaletteBase).Write(Head).Write(Hair).Write(DefaultHair).Write(Eyes).Write(DefaultEyes).Write(Nose).Write(DefaultNose)
            .Write(Mouth).Write(DefaultMouth).Write(SkinPalette).Write(HairPalette).Write(EyesPalette).Write(Setup).Write(Grounded).Write(Unused);
}

/// <summary>The barber's two messages: the server opens the chair, the client asks for the new look. Leaving sends nothing.</summary>
public static class BarberMessages
{
    public const uint StartEvent = 0x0075, FinishAction = 0x0311;

    public static GameMessage Finish(uint seq, BarberLook look) => ClientMessages.GameAction(seq, (GameActionType)FinishAction, look.Write);
}

/// <summary>What the barber can change, as rows to step through.</summary>
public enum BarberFeature { Skin, HairStyle, HairColour, HairShade, EyeColour, Eyes, Nose, Mouth }

/// <summary>
/// A new look being chosen at the barber. It only offers what the character's heritage and gender
/// may have at creation, because the server refuses the whole change if one value is off.
/// </summary>
public sealed class BarberDraft
{
    private const uint Umbraen = 5, Gear = 6, Empyrean = 9, Penumbraen = 10, Undead = 11, Olthoi = 12, OlthoiAcid = 13;

    /// <summary>Models with a crown or flames, and the same models without.</summary>
    private static readonly (uint With, uint Without)[] Adorned =
    [
        (0x0200196F, 0x02001A5F), (0x02001970, 0x02001A5E), // Umbraen crowns
        (0x0200196E, 0x02001A5D), (0x0200196D, 0x02001A5C), // Penumbraen crowns
        (0x02001A9C, 0x02001A9E), (0x02001A9D, 0x02001A96), // Undead flames, men: skeleton, zombie
        (0x02001AA0, 0x02001A9F), (0x02001AA1, 0x02001AA2), // and women
    ];

    private readonly BarberLook _start;
    private readonly uint _heritage;
    private readonly SexOptions _sex;
    private readonly Func<uint, PaletteSet?> _paletteSets;
    private readonly Func<uint, IReadOnlySet<uint>?> _headTextures;
    private readonly int[] _choice = new int[Enum.GetValues<BarberFeature>().Length];
    private readonly Random _random;
    private readonly PaletteSet? _skins;

    /// <param name="paletteSets">Reads a palette set (0x0F…).</param>
    /// <param name="headTextures">The textures (0x05…) on a head model, or null when unknown.</param>
    public BarberDraft(uint heritage, SexOptions sex, BarberLook start, Func<uint, PaletteSet?> paletteSets, Func<uint, IReadOnlySet<uint>?>? headTextures = null, int seed = 0)
    {
        (_heritage, _sex, _start, _paletteSets) = (heritage, sex, start, paletteSets);
        _headTextures = headTextures ?? (_ => null);
        _random = seed == 0 ? new Random() : new Random(seed);
        _skins = paletteSets(sex.SkinPaletteSet);
        Reset();
    }

    /// <summary>
    /// The heritage and gender to choose from: the character's own, or (when those aren't known) the
    /// first pair whose model is the one the barber was told.
    /// </summary>
    public static (Heritage Heritage, SexOptions Sex)? Find(CharGenData data, int heritage, int gender, BarberLook look)
    {
        foreach (var h in data.Heritages)
            foreach (var s in h.Genders)
                if (h.Id == heritage && s.Id == gender) return (h, s);
        foreach (var h in data.Heritages)
            foreach (var s in h.Genders)
                if (s.BasePalette == look.PaletteBase && (s.Setup == look.Setup || s.HairStyles.Any(x => x.AlternateSetup != 0 && x.AlternateSetup == look.Setup))) return (h, s);
        return null;
    }

    public event Action? Changed;

    /// <summary>Gear Knights and Olthoi have one head: the server takes no other.</summary>
    public bool HasHairStyles => _heritage is not (Gear or Olthoi or OlthoiAcid);

    /// <summary>The heritage's own choice ("Crown", "Flames", "Float"), or null.</summary>
    public string? SpecialName => _heritage switch
    {
        Umbraen or Penumbraen => "Crown",
        Undead => "Flames",
        Empyrean => "Float",
        _ => null,
    };

    /// <summary>Whether the crown or flames are worn, or the Empyrean floats.</summary>
    public bool Special { get; private set; }

    public void SetSpecial(bool on)
    {
        if (SpecialName is null || Special == on) return;
        Special = on;
        Changed?.Invoke();
    }

    public int Choices(BarberFeature f) => f switch
    {
        BarberFeature.Skin => _skins?.Palettes.Count ?? 0,
        BarberFeature.HairStyle => HasHairStyles ? _sex.HairStyles.Count : 0,
        BarberFeature.HairColour => _sex.HairColors.Count,
        BarberFeature.HairShade => HairSet?.Palettes.Count ?? 0,
        BarberFeature.EyeColour => _sex.EyeColors.Count,
        BarberFeature.Eyes => _sex.Eyes.Count,
        BarberFeature.Nose => _sex.Noses.Count,
        BarberFeature.Mouth => _sex.Mouths.Count,
        _ => 0,
    };

    /// <summary>The current choice, from 0.</summary>
    public int Choice(BarberFeature f) => _choice[(int)f];

    public string Describe(BarberFeature f) => Choices(f) is var n and > 0 ? $"{Choice(f) + 1} of {n}" : "-";

    public void Step(BarberFeature f, int by)
    {
        int n = Choices(f);
        if (n > 1) Set(f, ((Choice(f) + by) % n + n) % n);
    }

    public void Set(BarberFeature f, int choice)
    {
        Put(f, choice);
        Changed?.Invoke();
    }

    private void Put(BarberFeature f, int choice)
    {
        _choice[(int)f] = Math.Clamp(choice, 0, Math.Max(0, Choices(f) - 1));
        if (f != BarberFeature.HairColour) return; // another colour may have fewer shades
        ref int shade = ref _choice[(int)BarberFeature.HairShade];
        shade = Math.Clamp(shade, 0, Math.Max(0, Choices(BarberFeature.HairShade) - 1));
    }

    /// <summary>Back to how the character sat down.</summary>
    public void Reset()
    {
        var s = _start;
        Put(BarberFeature.Skin, IndexOf(_skins?.Palettes, p => p == s.SkinPalette));
        int style = IndexOf(_sex.HairStyles, h => Has(h.Look, s.Head) && h.Look.TextureChanges.Any(t => t.NewTexture == s.Hair));
        if (style < 0) style = IndexOf(_sex.HairStyles, h => Has(h.Look, s.Head));
        Put(BarberFeature.HairStyle, style);
        int colour = IndexOf(_sex.HairColors, c => _paletteSets(c)?.Palettes.Contains(s.HairPalette) == true);
        Put(BarberFeature.HairColour, colour);
        Put(BarberFeature.HairShade, IndexOf(HairSet?.Palettes, p => p == s.HairPalette));
        Put(BarberFeature.EyeColour, IndexOf(_sex.EyeColors, p => p == s.EyesPalette));
        Put(BarberFeature.Eyes, IndexOf(_sex.Eyes, e => Uses(EyesOf(e), s.Eyes)));
        Put(BarberFeature.Nose, IndexOf(_sex.Noses, e => Uses(e.Look, s.Nose)));
        Put(BarberFeature.Mouth, IndexOf(_sex.Mouths, e => Uses(e.Look, s.Mouth)));
        Special = SpecialName is not null && (_heritage == Empyrean ? s.Grounded == 0 : Adorned.All(a => a.Without != s.Setup));
        Changed?.Invoke();

        static bool Has(ObjDesc d, uint head) => d.PartChanges.Any(p => p.GfxObjId == head);
        static bool Uses(ObjDesc d, uint texture) => d.TextureChanges.Any(t => t.NewTexture == texture);
    }

    /// <summary>A look at random: everything but the crown, flames or floating.</summary>
    public void Randomize()
    {
        foreach (var f in Enum.GetValues<BarberFeature>())
            if (Choices(f) is var n and > 0) Put(f, _random.Next(n));
        Changed?.Invoke();
    }

    /// <summary>True when accepting would change something.</summary>
    public bool IsChanged => Build() != _start;

    /// <summary>The look as the server takes it.</summary>
    public BarberLook Build()
    {
        var style = Style;
        uint head = style?.Look.PartChanges.FirstOrDefault().GfxObjId ?? _start.Head;
        var hair = style is null ? new TextureChange(0, _start.DefaultHair, _start.Hair) : Pick(style.Look, head, _start.DefaultHair);
        var eyes = At(_sex.Eyes, BarberFeature.Eyes) is { } e ? Pick(EyesOf(e), head, _start.DefaultEyes) : new TextureChange(0, _start.DefaultEyes, _start.Eyes);
        var nose = At(_sex.Noses, BarberFeature.Nose) is { } n ? Pick(n.Look, head, _start.DefaultNose) : new TextureChange(0, _start.DefaultNose, _start.Nose);
        var mouth = At(_sex.Mouths, BarberFeature.Mouth) is { } m ? Pick(m.Look, head, _start.DefaultMouth) : new TextureChange(0, _start.DefaultMouth, _start.Mouth);
        return new BarberLook
        {
            PaletteBase = _sex.BasePalette,
            Head = head,
            Hair = hair.NewTexture, DefaultHair = hair.OldTexture,
            Eyes = eyes.NewTexture, DefaultEyes = eyes.OldTexture,
            Nose = nose.NewTexture, DefaultNose = nose.OldTexture,
            Mouth = mouth.NewTexture, DefaultMouth = mouth.OldTexture,
            SkinPalette = Pal(_skins?.Palettes, BarberFeature.Skin, _start.SkinPalette),
            HairPalette = Pal(HairSet?.Palettes, BarberFeature.HairShade, _start.HairPalette),
            EyesPalette = Pal(_sex.EyeColors, BarberFeature.EyeColour, _start.EyesPalette),
            Setup = SetupFor(style),
            Grounded = _heritage == Empyrean && !Special ? 1u : 0u,
            Unused = _start.Unused,
        };
    }

    /// <summary>
    /// How the character would look, wearing what they wear (<paramref name="now"/>, without
    /// headgear: it would hide the hair). For the picture in the window.
    /// </summary>
    public (uint Setup, ObjDesc Look) Dress(ObjDesc now)
    {
        var b = Build();
        byte part = HeadPart;
        var parts = now.PartChanges.Where(p => p.PartIndex != part || b.Head == 0).ToList();
        if (b.Head != 0) parts.Add(new AnimPartChange(part, b.Head));
        var textures = now.TextureChanges.Where(t => t.PartIndex != part).ToList();
        foreach (var (old, @new) in new[] { (b.DefaultHair, b.Hair), (b.DefaultEyes, b.Eyes), (b.DefaultNose, b.Nose), (b.DefaultMouth, b.Mouth) })
            if (old != 0 && @new != 0) textures.Add(new TextureChange(part, old, @new));
        var palettes = new List<SubPalette>();
        foreach (var (id, offset, length) in new (uint, byte, byte)[] { (b.SkinPalette, 0, 24), (b.HairPalette, 24, 8), (b.EyesPalette, 32, 8) })
            if (id != 0) palettes.Add(new SubPalette(id, offset, length));
        palettes.AddRange(now.SubPalettes.Where(p => (p.Offset, p.Length) is not ((0, 24) or (24, 8) or (32, 8))));
        return (b.Setup, new ObjDesc { PaletteBase = b.PaletteBase, SubPalettes = palettes, TextureChanges = textures, PartChanges = parts });
    }

    /// <summary>The motions to show the look with: an Empyrean floats or walks; everyone else keeps their own (null).</summary>
    public uint? MotionTable => _heritage != Empyrean ? null
        : (_sex.Id == 1, Special) switch { (true, true) => 0x0900020B, (true, false) => 0x0900020E, (false, true) => 0x0900020A, _ => 0x0900020D };

    /// <summary>The model part that is the head.</summary>
    public byte HeadPart => Style?.Look.PartChanges.FirstOrDefault().PartIndex ?? 16;

    private HairStyle? Style => HasHairStyles ? At(_sex.HairStyles, BarberFeature.HairStyle) : null;
    private PaletteSet? HairSet => At(_sex.HairColors, BarberFeature.HairColour) is var id and not 0 ? _paletteSets(id) : null;
    private ObjDesc EyesOf(EyeStrip e) => Style?.Bald == true ? e.LookBald : e.Look;

    private uint SetupFor(HairStyle? style)
    {
        uint setup = style is { AlternateSetup: not 0 } ? style.AlternateSetup : _sex.Setup;
        if (!Special && _heritage != Empyrean)
            foreach (var (with, without) in Adorned)
                if (with == setup) return without;
        return setup;
    }

    /// <summary>
    /// The one change of a strip that fits the head (an Undead's strips hold one for skeletons and
    /// one for zombies): the texture that is on it, else the one replaced so far, else the first.
    /// </summary>
    private TextureChange Pick(ObjDesc strip, uint head, uint replacedNow)
    {
        var all = strip.TextureChanges;
        if (all.Count == 0) return default;
        if (all.Count == 1) return all[0];
        if (_headTextures(head) is { } on)
            foreach (var t in all)
                if (on.Contains(t.OldTexture)) return t;
        foreach (var t in all)
            if (t.OldTexture == replacedNow) return t;
        return all[0];
    }

    private T? At<T>(IReadOnlyList<T> list, BarberFeature f) => Choice(f) < list.Count ? list[Choice(f)] : default;
    private uint Pal(IReadOnlyList<uint>? list, BarberFeature f, uint otherwise) => list is not null && Choice(f) < list.Count ? list[Choice(f)] : otherwise;

    private static int IndexOf<T>(IReadOnlyList<T>? list, Func<T, bool> match)
    {
        for (int i = 0; i < (list?.Count ?? 0); i++)
            if (match(list![i])) return i;
        return -1;
    }
}
