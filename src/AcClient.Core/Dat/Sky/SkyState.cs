using System.Numerics;

namespace AcClient.Core.Dat.Sky;

/// <summary>
/// A sky object as shown at one moment: which model, how far it has turned along its arc
/// (<see cref="Angle"/>, degrees about the north axis, 0 = east horizon, 90 = overhead), its extra
/// turn about the vertical (<see cref="Heading"/>, degrees counter-clockwise from above), how opaque
/// and how bright (both 0..1) it is.
/// </summary>
public sealed record VisibleSkyObject(int Index, SkyObjectDesc Desc, uint GfxObjId, float Angle, float Heading, float Opacity, float Brightness);

/// <summary>The sky's lighting, fog and objects at one time of day (colours are the dat's sRGB bytes as 0..1).</summary>
public sealed record SkyState(
    double DayFraction,
    float SunHeading, float SunPitch, Vector3 SunColor, float SunBrightness,
    Vector3 AmbientColor, float AmbientBrightness,
    Vector3 FogColor, float FogStart, float FogEnd,
    IReadOnlyList<VisibleSkyObject> Objects)
{
    /// <summary>Unit vector toward the light in AC axes (x east, y north, z up).</summary>
    public Vector3 SunDirection
    {
        get
        {
            float h = SunHeading * MathF.PI / 180f, p = SunPitch * MathF.PI / 180f;
            return new Vector3(MathF.Sin(h) * MathF.Cos(p), MathF.Cos(h) * MathF.Cos(p), MathF.Sin(p));
        }
    }
}

/// <summary>Interpolates a <see cref="DayGroup"/>'s keyframes and sky objects, and picks a day's group.</summary>
public static class SkyEvaluator
{
    /// <summary>The sky of <paramref name="group"/> at a time of day (0..1).</summary>
    public static SkyState Evaluate(DayGroup group, double dayFraction)
    {
        float t = (float)(dayFraction - Math.Floor(dayFraction));
        var keys = group.Keyframes;
        if (keys.Count == 0)
            return new SkyState(t, 90, 45, Vector3.One, 1, Vector3.One, 0.4f, new Vector3(0.75f), 150, 1500, ObjectsAt(group, t, null, null, 0));

        // The keyframe in force and the next one (wrapping into tomorrow), and how far between them.
        int i = keys.Count - 1;
        for (int k = 0; k < keys.Count; k++)
            if (keys[k].Begin <= t) i = k;
        var a = keys[i];
        var b = keys[(i + 1) % keys.Count];
        float start = a.Begin <= t ? a.Begin : a.Begin - 1f;
        float end = b.Begin > start ? b.Begin : b.Begin + 1f;
        float u = end - start > 1e-6f ? Math.Clamp((t - start) / (end - start), 0f, 1f) : 0f;

        return new SkyState(t,
            SunHeading: Lerp(a.DirHeading, b.DirHeading, u),
            SunPitch: Lerp(a.DirPitch, b.DirPitch, u),
            SunColor: Vector3.Lerp(Rgb(a.DirColor), Rgb(b.DirColor), u),
            SunBrightness: Lerp(a.DirBright, b.DirBright, u),
            AmbientColor: Vector3.Lerp(Rgb(a.AmbColor), Rgb(b.AmbColor), u),
            AmbientBrightness: Lerp(a.AmbBright, b.AmbBright, u),
            FogColor: Vector3.Lerp(Rgb(a.WorldFogColor), Rgb(b.WorldFogColor), u),
            FogStart: Lerp(a.MinWorldFog, b.MinWorldFog, u),
            FogEnd: Lerp(a.MaxWorldFog, b.MaxWorldFog, u),
            Objects: ObjectsAt(group, t, a, b, u));
    }

    /// <summary>
    /// The day group for a day: a repeatable roll on the day number against the groups'
    /// <see cref="DayGroup.ChanceOfOccur"/> weights, so every client sees the same sky all day.
    /// (The retail client's own roll is not known; this one only keeps the odds.)
    /// </summary>
    public static int PickDayGroup(IReadOnlyList<DayGroup> groups, long dayNumber)
    {
        if (groups.Count <= 1) return 0;
        double total = groups.Sum(g => Math.Max(0f, g.ChanceOfOccur));
        if (total <= 0) return 0;

        // SplitMix64 of the day number: well spread, and the same everywhere.
        ulong z = unchecked((ulong)dayNumber + 0x9E3779B97F4A7C15UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;
        double roll = (z >> 11) * (1.0 / (1UL << 53)) * total;

        for (int i = 0; i < groups.Count; i++)
        {
            roll -= Math.Max(0f, groups[i].ChanceOfOccur);
            if (roll < 0) return i;
        }
        return groups.Count - 1;
    }

    private static List<VisibleSkyObject> ObjectsAt(DayGroup group, float t, SkyKeyframe? a, SkyKeyframe? b, float u)
    {
        var visible = new List<VisibleSkyObject>();
        for (int index = 0; index < group.SkyObjects.Count; index++)
        {
            var o = group.SkyObjects[index];
            if (!Progress(o, t, out float p)) continue;

            var ra = Replacement(a, index);
            var rb = Replacement(b, index);
            float transparent = Lerp(Transparency(ra), Transparency(rb), u);
            float luminosity = Lerp(ra?.Luminosity ?? 0, rb?.Luminosity ?? 0, u);
            uint gfx = ra is { GfxObjId: not 0 } ? ra.GfxObjId : o.GfxObjId;

            visible.Add(new VisibleSkyObject(index, o, gfx,
                Angle: Lerp(o.BeginAngle, o.EndAngle, p),
                Heading: Lerp(ra?.Rotate ?? 0, rb?.Rotate ?? 0, u),
                Opacity: Math.Clamp(1f - transparent / 100f, 0f, 1f),
                // A luminosity of 0 leaves the object at its own brightness.
                Brightness: luminosity > 0 ? Math.Clamp(luminosity / 100f, 0f, 1f) : 1f));
        }
        return visible;
    }

    /// <summary>Whether the object is up at <paramref name="t"/>, and how far (0..1) through its window.</summary>
    private static bool Progress(SkyObjectDesc o, float t, out float progress)
    {
        progress = 0;
        if (o.AlwaysVisible) return true;
        float begin = o.BeginTime, end = o.EndTime;
        if (end < begin) end += 1f; // window wraps past midnight
        float now = t < begin && t + 1f <= end ? t + 1f : t;
        if (now < begin || now > end) return false;
        progress = (now - begin) / (end - begin);
        return true;
    }

    private static SkyObjectReplace? Replacement(SkyKeyframe? key, int index)
    {
        if (key is null) return null;
        foreach (var r in key.Replacements)
            if (r.ObjectIndex == index) return r;
        return null;
    }

    /// <summary>Percent transparent; negative (the dat's -1) means "not faded".</summary>
    private static float Transparency(SkyObjectReplace? r) => r is null ? 0 : Math.Max(0, r.Transparent);

    private static float Lerp(float a, float b, float u) => a + (b - a) * u;

    private static Vector3 Rgb(uint argb) => new(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f);
}
