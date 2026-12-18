using AcClient.Core.Dat;
using AcClient.Core.Dat.Sky;

namespace AcClient.Core.Tests.Sky;

/// <summary>The Region's calendar and sky from the retail portal dat (read-only), when installed.</summary>
public sealed class RegionSkyFixture : IDisposable
{
    public static readonly string PortalPath = TestDats.File("client_portal.dat");
    private readonly DatDatabase? _portal;

    public RegionSkyFixture()
    {
        if (!File.Exists(PortalPath)) return;
        _portal = new DatDatabase(PortalPath);
        Sky = RegionSky.Load(_portal, out _);
    }

    public RegionSky? Sky { get; }

    public void Dispose() => _portal?.Dispose();
}

public class RegionSkyTests(RegionSkyFixture fixture) : IClassFixture<RegionSkyFixture>
{
    [Fact]
    public void ParsesTheRetailCalendar()
    {
        if (fixture.Sky is not { } sky) return;
        var t = sky.Time;
        Assert.Equal(3600, t.ZeroTimeOfYear);
        Assert.Equal(10u, t.ZeroYear);
        Assert.Equal(7620f, t.DayLength);
        Assert.Equal(360u, t.DaysPerYear);
        Assert.Equal("P.Y.", t.YearSpec);
        Assert.Equal(16, t.TimesOfDay.Count);
        Assert.Equal("Darktide", t.TimesOfDay[0].Name);
        Assert.Equal("Dawnsong", t.TimesOfDay[4].Name);
        Assert.Equal(0.25f, t.TimesOfDay[4].Start);
        Assert.False(t.TimesOfDay[4].IsNight);
        Assert.True(t.TimesOfDay[14].IsNight); // Gloaming
        Assert.Equal(6, t.DaysOfWeek.Count);
        Assert.Equal(12, t.Seasons.Count);
        Assert.Equal("Morningthaw", t.Seasons[0].Name);
    }

    [Fact]
    public void ParsesTheSkyDesc()
    {
        if (fixture.Sky is not { } sky) return;
        Assert.Equal(15, sky.LightTickSize);
        Assert.Equal(20, sky.DayGroups.Count);
        Assert.Equal(100f, sky.DayGroups.Sum(g => g.ChanceOfOccur), 3);

        var sunny = sky.DayGroups[0];
        Assert.Equal("Sunny", sunny.Name);
        Assert.Equal(7, sunny.SkyObjects.Count);
        Assert.Equal(11, sunny.Keyframes.Count);
        Assert.Equal(0x010015EEu, sunny.SkyObjects[0].GfxObjId); // sky box
        Assert.Equal(0x01001348u, sunny.SkyObjects[5].GfxObjId); // sun
        Assert.Equal(-23f, sunny.SkyObjects[5].BeginAngle);
        Assert.Equal(203f, sunny.SkyObjects[5].EndAngle);
        Assert.Contains(sky.DayGroups, g => g.Name == "Rainy" && g.SkyObjects.Count == 19 && g.Keyframes.Count == 13);
        Assert.All(sky.DayGroups, g => Assert.True(g.Keyframes.Zip(g.Keyframes.Skip(1)).All(p => p.First.Begin <= p.Second.Begin)));
    }

    [Fact]
    public void EvaluatesNoonDawnAndNight()
    {
        if (fixture.Sky is not { } sky) return;
        var sunny = sky.DayGroups[0];

        var noon = SkyEvaluator.Evaluate(sunny, 0.55);
        Assert.Equal(90f, noon.SunHeading, 3);       // east of the meridian until 0.61
        Assert.InRange(noon.SunPitch, 20f, 90f);
        Assert.True(noon.SunDirection.Z > 0.5f);
        Assert.Equal(2400f, noon.FogEnd, 1);
        var sun = Assert.Single(noon.Objects, o => o.Index == 5);
        Assert.InRange(sun.Angle, 80f, 100f);        // about overhead
        Assert.Equal(0f, Assert.Single(noon.Objects, o => o.Index == 1).Opacity, 3); // no stars by day

        var night = SkyEvaluator.Evaluate(sunny, 0.05);
        Assert.DoesNotContain(night.Objects, o => o.Index == 5); // the sun is down
        Assert.Equal(1f, Assert.Single(night.Objects, o => o.Index == 1).Opacity, 3);
        Assert.Equal(0.11f, Assert.Single(night.Objects, o => o.Index == 0).Brightness, 3);
        Assert.Equal(400f, night.FogEnd, 1);
        Assert.True(night.SunBrightness < noon.SunBrightness);

        // Halfway between the 0.21 and 0.27 keyframes.
        var dawn = SkyEvaluator.Evaluate(sunny, 0.24);
        Assert.Equal(15f, dawn.SunPitch, 2);
        Assert.Equal(0.6f, dawn.SunBrightness, 3);
    }

    [Fact]
    public void WrapsPastMidnight()
    {
        if (fixture.Sky is not { } sky) return;
        var late = SkyEvaluator.Evaluate(sky.DayGroups[0], 0.9995);
        Assert.Equal(0.25f, late.SunBrightness, 2);
        Assert.Equal(0.3, SkyEvaluator.Evaluate(sky.DayGroups[0], 1.3).DayFraction, 4);
    }
}

public class DerethTimeTests
{
    private static readonly DerethTime Clock = new(DerethTime.RetailCalendar with
    {
        TimesOfDay = new[] { "Darktide", "Darktide-and-Half", "Foredawn", "Foredawn-and-Half", "Dawnsong", "Dawnsong-and-Half",
            "Morntide", "Morntide-and-Half", "Midsong", "Midsong-and-Half", "Warmtide", "Warmtide-and-Half",
            "Evensong", "Evensong-and-Half", "Gloaming", "Gloaming-and-Half" }
            .Select((name, i) => new TimeOfDayName(i / 16f, i < 4 || i >= 14, name)).ToArray(),
        Seasons = [new(0, "Morningthaw"), new(30, "Solclaim"), new(270, "Snowreap")],
    });

    // ACE's DerethDateTime anchors: tick 0 is Morningthaw 1, 10 P.Y., Morntide-and-Half; tick 210
    // is Midsong; 210 + 8 hours (476.25 ticks each) starts Morningthaw 2 at Darktide.
    [Theory]
    [InlineData(0, "Morntide-and-Half")]
    [InlineData(210, "Midsong")]
    [InlineData(4020, "Darktide")]
    [InlineData(4020 + 4 * 476.25, "Dawnsong")]
    [InlineData(4020 + 14 * 476.25 + 1, "Gloaming")]
    public void HoursMatchAce(double ticks, string hour) => Assert.Equal(hour, Clock.HourName(ticks));

    [Fact]
    public void DaysAndYearsMatchAce()
    {
        Assert.Equal(0, Clock.DayFraction(4020), 9);
        Assert.Equal(0.5, Clock.DayFraction(210), 9);
        Assert.Equal("Morningthaw 1, 10 P.Y., Morntide-and-Half", Clock.Describe(0));
        Assert.Equal("Morningthaw 2, 10 P.Y., Darktide", Clock.Describe(4020));
        Assert.Equal("Snowreap 1, 10 P.Y., Darktide", Clock.Describe(4020 + 7620 * 269)); // ACE yearZeroTicks
        Assert.Equal(11, Clock.Year(4020 + 7620 * 359));                                    // ACE yearOneTicks
        Assert.True(Clock.IsNight(4020));
        Assert.False(Clock.IsNight(210));
    }

    [Fact]
    public void DayGroupPickIsStableAndKeepsTheOdds()
    {
        var groups = Enumerable.Range(0, 4).Select(i => new DayGroup(i == 0 ? 70 : 10, $"g{i}", [], [])).ToList();
        Assert.Equal(SkyEvaluator.PickDayGroup(groups, 1234), SkyEvaluator.PickDayGroup(groups, 1234));
        int first = Enumerable.Range(0, 10000).Count(d => SkyEvaluator.PickDayGroup(groups, d) == 0);
        Assert.InRange(first, 6700, 7300);
    }
}
