using AcClient.Core.Net;

namespace AcClient.Core.World.Appearance;

/// <summary>
/// A range of palette colours replaced from another palette (0x04). On the wire the offset and
/// length are in units of 8 colours, and a length of 0 means the whole 2048-colour palette.
/// </summary>
public readonly record struct SubPalette(uint PaletteId, byte Offset, byte Length)
{
    /// <summary>First palette index replaced.</summary>
    public int FirstColor => Offset * 8;
    /// <summary>Number of palette entries replaced.</summary>
    public int ColorCount => (Length == 0 ? 256 : Length) * 8;
}

/// <summary>On one part, every surface using SurfaceTexture <paramref name="OldTexture"/> uses <paramref name="NewTexture"/> instead (both 0x05…).</summary>
public readonly record struct TextureChange(byte PartIndex, uint OldTexture, uint NewTexture);

/// <summary>Part <paramref name="PartIndex"/> of the Setup is drawn with GfxObj <paramref name="GfxObjId"/> (0x01…) instead.</summary>
public readonly record struct AnimPartChange(byte PartIndex, uint GfxObjId);

/// <summary>
/// How an object differs from its Setup's defaults: palette swaps (skin, hair, clothing
/// colours), texture swaps (faces, clothing patterns) and replaced parts (heads, armour).
/// This is the "ModelData" block of CreateObject and ObjDescEvent.
/// </summary>
public sealed class ObjDesc
{
    public static ObjDesc Empty { get; } = new();

    /// <summary>The base palette (0x04…) sent with the subpalettes; 0 when there are none.</summary>
    public uint PaletteBase { get; init; }
    public IReadOnlyList<SubPalette> SubPalettes { get; init; } = [];
    public IReadOnlyList<TextureChange> TextureChanges { get; init; } = [];
    public IReadOnlyList<AnimPartChange> PartChanges { get; init; } = [];

    public bool IsEmpty => SubPalettes.Count == 0 && TextureChanges.Count == 0 && PartChanges.Count == 0;

    /// <summary>
    /// Reads ModelData: byte 0x11, byte counts of subpalettes, texture changes and part
    /// changes, the base palette (only if there are subpalettes), the three lists of packed
    /// ids, then padding to a 4-byte boundary.
    /// </summary>
    public static ObjDesc Read(ref PacketReader r)
    {
        r.ReadByte(); // 0x11
        int palettes = r.ReadByte(), textures = r.ReadByte(), parts = r.ReadByte();

        uint paletteBase = palettes > 0 ? r.ReadPackedDword(0x04000000) : 0;
        var subPalettes = new SubPalette[palettes];
        for (int i = 0; i < palettes; i++)
            subPalettes[i] = new SubPalette(r.ReadPackedDword(0x04000000), r.ReadByte(), r.ReadByte());

        var textureChanges = new TextureChange[textures];
        for (int i = 0; i < textures; i++)
            textureChanges[i] = new TextureChange(r.ReadByte(), r.ReadPackedDword(0x05000000), r.ReadPackedDword(0x05000000));

        var partChanges = new AnimPartChange[parts];
        for (int i = 0; i < parts; i++)
            partChanges[i] = new AnimPartChange(r.ReadByte(), r.ReadPackedDword(0x01000000));

        r.Align();
        return new ObjDesc { PaletteBase = paletteBase, SubPalettes = subPalettes, TextureChanges = textureChanges, PartChanges = partChanges };
    }

    /// <summary>Writes the wire form <see cref="Read"/> parses (for tests and tools).</summary>
    public void Write(PacketWriter w)
    {
        w.Write((byte)0x11).Write((byte)SubPalettes.Count).Write((byte)TextureChanges.Count).Write((byte)PartChanges.Count);
        if (SubPalettes.Count > 0) WritePacked(w, PaletteBase, 0x04000000);
        foreach (var p in SubPalettes) { WritePacked(w, p.PaletteId, 0x04000000); w.Write(p.Offset).Write(p.Length); }
        foreach (var t in TextureChanges) { w.Write(t.PartIndex); WritePacked(w, t.OldTexture, 0x05000000); WritePacked(w, t.NewTexture, 0x05000000); }
        foreach (var c in PartChanges) { w.Write(c.PartIndex); WritePacked(w, c.GfxObjId, 0x01000000); }
        w.Align();
    }

    private static void WritePacked(PacketWriter w, uint id, uint knownType)
    {
        uint v = id == 0 ? 0 : id - knownType;
        if (v <= 0x7FFF) w.Write((ushort)v);
        else w.Write((ushort)(0x8000 | (v >> 16))).Write((ushort)v);
    }
}
