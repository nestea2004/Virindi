namespace AcClient.Core.Dat.Textures;

/// <summary>
/// Resolves and decodes textures from the portal dat (and optionally client_highres.dat), with caching.
/// <list type="bullet">
/// <item>0x08 Surface: solid colour (1x1 image) or a 0x05 SurfaceTexture plus palette override.</item>
/// <item>0x05 SurfaceTexture: list of 0x06 RenderSurfaces, highest quality first. The high-res
/// entries live only in client_highres.dat, under their own ids; the portal dat has the lower ones.</item>
/// <item>0x06 RenderSurface: the pixels. Indexed formats use a 0x04 Palette from the portal dat.</item>
/// </list>
/// Lookups never throw: failures return null and record a reason (see <see cref="GetFailureReason"/>).
/// Thread-safe.
/// </summary>
public sealed class TextureLibrary
{
    private readonly DatDatabase _portal;
    private readonly DatDatabase? _highRes;
    private readonly object _lock = new();
    private readonly object _readLock = new();
    private readonly TextureLru<(uint Id, uint Palette, bool Clip, PaletteSwap? Swap), RgbaImage?> _images = new(128 * 1024 * 1024);
    private readonly Dictionary<uint, SurfaceInfo?> _surfaces = new();
    private readonly Dictionary<uint, Palette?> _palettes = new();
    private readonly Dictionary<uint, bool> _indexed = new();
    private readonly Dictionary<uint, string> _failures = new();

    /// <param name="highRes">client_highres.dat, if available.</param>
    /// <param name="preferHighRes">Pick the first (largest) RenderSurface of a SurfaceTexture rather than the last.</param>
    public TextureLibrary(DatDatabase portal, DatDatabase? highRes = null, bool preferHighRes = true)
    {
        _portal = portal;
        _highRes = highRes;
        PreferHighRes = preferHighRes;
    }

    public bool PreferHighRes { get; }

    /// <summary>Why the last lookup of <paramref name="id"/> returned null, if it did.</summary>
    public string? GetFailureReason(uint id)
    {
        lock (_lock) return _failures.GetValueOrDefault(id);
    }

    /// <summary>Surface properties (flags, colour, translucency...), or null if missing or unreadable.</summary>
    public SurfaceInfo? GetSurfaceInfo(uint surfaceId)
    {
        lock (_lock)
        {
            if (_surfaces.TryGetValue(surfaceId, out var cached)) return cached;
            SurfaceInfo? info = null;
            var data = SafeRead(_portal, surfaceId);
            if (data is null) Fail(surfaceId, GetFailureReason(surfaceId) ?? "Surface not found in portal dat.");
            else
            {
                try { info = SurfaceInfo.Parse(surfaceId, data); }
                catch (Exception e) { Fail(surfaceId, $"Bad surface: {e.Message}"); }
            }
            _surfaces[surfaceId] = info;
            return info;
        }
    }

    /// <summary>
    /// The image of a Surface (0x08): a 1x1 image for solid colours, otherwise its decoded texture
    /// with the surface's palette and clip-map rules applied. Translucency is not baked in.
    /// </summary>
    public RgbaImage? GetSurface(uint surfaceId) => GetSurface(surfaceId, 0, null);

    /// <summary>
    /// The image of a Surface as an object wears it: with its SurfaceTexture replaced by
    /// <paramref name="textureOverride"/> (0x05…, 0 for none) and, for indexed textures, the
    /// palette changed by <paramref name="swap"/>. Cached per (texture, palette, swap).
    /// </summary>
    public RgbaImage? GetSurface(uint surfaceId, uint textureOverride, PaletteSwap? swap)
    {
        var info = GetSurfaceInfo(surfaceId);
        if (info is null) return null;
        if (info.IsSolid)
        {
            uint c = info.ColorArgb;
            return RgbaImage.Solid((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
        }
        uint textureId = textureOverride != 0 ? textureOverride : info.TextureId;
        var image = Get(textureId, info.PaletteId, info.IsClipMap, swap is { Ranges.Count: > 0 } ? swap : null);
        if (image is null) Fail(surfaceId, $"Texture 0x{textureId:X8}: {GetFailureReason(textureId)}");
        return image;
    }

    /// <summary>A decoded SurfaceTexture (0x05) or RenderSurface (0x06), using its default palette.</summary>
    public RgbaImage? GetTexture(uint textureId) => Get(textureId, 0, false, null);

    /// <summary>Reads a RenderSurface (0x06) header and raw data, from the high-res dat first.</summary>
    public RenderSurface? GetRenderSurface(uint renderSurfaceId)
    {
        var data = (_highRes is null ? null : SafeRead(_highRes, renderSurfaceId)) ?? SafeRead(_portal, renderSurfaceId);
        if (data is null) { Fail(renderSurfaceId, GetFailureReason(renderSurfaceId) ?? "RenderSurface not found in any dat."); return null; }
        try { return RenderSurface.Parse(data); }
        catch (Exception e) { Fail(renderSurfaceId, $"Bad RenderSurface: {e.Message}"); return null; }
    }

    /// <summary>The RenderSurface id a SurfaceTexture (0x05) resolves to, or a 0x06 id unchanged.</summary>
    public uint? ResolveRenderSurfaceId(uint textureId)
    {
        if (textureId >> 24 != 0x05) return textureId;
        var data = SafeRead(_portal, textureId);
        if (data is null) { Fail(textureId, GetFailureReason(textureId) ?? "SurfaceTexture not found in portal dat."); return null; }
        SurfaceTexture st;
        try { st = SurfaceTexture.Parse(data); }
        catch (Exception e) { Fail(textureId, $"Bad SurfaceTexture: {e.Message}"); return null; }

        var order = PreferHighRes ? st.Textures : st.Textures.Reverse();
        foreach (uint id in order)
            if (Contains(_portal, id) || (_highRes is not null && Contains(_highRes, id)))
                return id;
        Fail(textureId, st.Textures.Length == 0
            ? "SurfaceTexture lists no RenderSurfaces."
            : $"None of its RenderSurfaces ({string.Join(", ", st.Textures.Select(t => $"0x{t:X8}"))}) are in the dats.");
        return null;
    }

    /// <summary>A palette (0x04), or null.</summary>
    public Palette? GetPalette(uint paletteId)
    {
        lock (_lock)
        {
            if (_palettes.TryGetValue(paletteId, out var cached)) return cached;
            Palette? palette = null;
            var data = SafeRead(_portal, paletteId);
            if (data is null) Fail(paletteId, GetFailureReason(paletteId) ?? "Palette not found in portal dat.");
            else
            {
                try { palette = Palette.Parse(data); }
                catch (Exception e) { Fail(paletteId, $"Bad palette: {e.Message}"); }
            }
            _palettes[paletteId] = palette;
            return palette;
        }
    }

    /// <summary>Drops all cached images (parsed surfaces and palettes are kept).</summary>
    public void ClearImageCache()
    {
        lock (_lock) _images.Clear();
    }

    private RgbaImage? Get(uint textureId, uint paletteOverride, bool clipMap, PaletteSwap? swap)
    {
        if (swap is not null && !IsIndexed(textureId)) swap = null; // palette swaps only touch indexed textures
        var key = (textureId, paletteOverride, clipMap, swap);
        lock (_lock)
            if (_images.TryGetValue(key, out var cached)) return cached;

        var image = Decode(textureId, paletteOverride, clipMap, swap);
        lock (_lock) _images.Store(key, image, image?.Pixels.LongLength ?? 0);
        return image;
    }

    /// <summary>Whether a SurfaceTexture / RenderSurface uses a palette (cached).</summary>
    public bool IsIndexed(uint textureId)
    {
        lock (_lock)
            if (_indexed.TryGetValue(textureId, out bool known)) return known;
        bool indexed = ResolveRenderSurfaceId(textureId) is uint rs && GetRenderSurface(rs) is { IsIndexed: true };
        lock (_lock) _indexed[textureId] = indexed;
        return indexed;
    }

    private RgbaImage? Decode(uint textureId, uint paletteOverride, bool clipMap, PaletteSwap? swap)
    {
        uint kind = textureId >> 24;
        if (kind is not (0x05 or 0x06))
        {
            Fail(textureId, $"0x{textureId:X8} is not a SurfaceTexture (0x05) or RenderSurface (0x06) id.");
            return null;
        }
        if (ResolveRenderSurfaceId(textureId) is not uint rsId) return null;
        var tex = GetRenderSurface(rsId);
        if (tex is null) { Propagate(textureId, rsId); return null; }

        uint[]? colors = null;
        if (tex.IsIndexed)
        {
            uint paletteId = paletteOverride != 0 ? paletteOverride : tex.DefaultPaletteId;
            var palette = GetPalette(paletteId);
            if (palette is null && tex.Format == SurfacePixelFormat.Index16)
            {
                Fail(textureId, $"Palette 0x{paletteId:X8} for 0x{rsId:X8}: {GetFailureReason(paletteId)}");
                return null;
            }
            colors = palette?.Colors;
            if (colors is not null && swap is not null) colors = swap.Apply(colors, GetPalette);
        }

        try { return PixelDecoder.Decode(tex, colors, clipMap); }
        catch (Exception e)
        {
            Fail(rsId, e.Message);
            Propagate(textureId, rsId);
            return null;
        }
    }

    // DatDatabase.Read is not safe to call concurrently (it seeks a shared stream outside its
    // lock), so reads made through this library are serialised here.
    private byte[]? SafeRead(DatDatabase dat, uint id)
    {
        try { lock (_readLock) return dat.Read(id); }
        catch (Exception e) { Fail(id, $"Read failed in {System.IO.Path.GetFileName(dat.Path)}: {e.Message}"); return null; }
    }

    private bool Contains(DatDatabase dat, uint id)
    {
        try { lock (_readLock) return dat.Contains(id); }
        catch { return false; }
    }

    private void Propagate(uint id, uint from)
    {
        if (id != from) Fail(id, $"0x{from:X8}: {GetFailureReason(from)}");
    }

    private void Fail(uint id, string reason)
    {
        lock (_lock) _failures[id] = reason;
    }
}
