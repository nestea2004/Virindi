namespace AcClient.Core.Dat.Sky;

/// <summary>
/// Dereth's clock from the Region's GameTime. The server's clock (ACE: Portal Year ticks, one per
/// real second, 0 = Morningthaw 1, 10 P.Y., Morntide-and-Half) is shifted by
/// <see cref="GameTimeDesc.ZeroTimeOfYear"/> so that whole days start at Darktide:
/// day = (ticks + ZeroTimeOfYear) / DayLength, its fractional part being the time of day.
/// </summary>
public sealed class DerethTime
{
    /// <summary>The retail calendar, for when the dats can't be read: 7620 s days, 360-day years.</summary>
    public static readonly GameTimeDesc RetailCalendar = new(3600, 10, 7620, 360, "P.Y.", [], [], []);

    public DerethTime(GameTimeDesc calendar) => Calendar = calendar;

    public GameTimeDesc Calendar { get; }

    /// <summary>Days since the calendar's zero, with the time of day as the fraction.</summary>
    public double Days(double serverTime) => (serverTime + Calendar.ZeroTimeOfYear) / Calendar.DayLength;

    /// <summary>Time of day, 0..1 from the start of Darktide (0.25 = Dawnsong, 0.5 = Midsong).</summary>
    public double DayFraction(double serverTime)
    {
        double days = Days(serverTime);
        return days - Math.Floor(days);
    }

    /// <summary>Whole days since the calendar's zero; picks the day's sky.</summary>
    public long DayNumber(double serverTime) => (long)Math.Floor(Days(serverTime));

    /// <summary>Day of the year, 0-based (0 = Morningthaw 1).</summary>
    public int DayOfYear(double serverTime) => (int)Mod(DayNumber(serverTime), Calendar.DaysPerYear);

    /// <summary>The year in the calendar's reckoning (10 at the server's zero).</summary>
    public long Year(double serverTime) => Calendar.ZeroYear + (long)Math.Floor((double)DayNumber(serverTime) / Calendar.DaysPerYear);

    /// <summary>The named hour a time of day falls in, or null when the calendar names none.</summary>
    public TimeOfDayName? HourAt(double dayFraction)
    {
        TimeOfDayName? hour = null;
        foreach (var h in Calendar.TimesOfDay)
            if (h.Start <= dayFraction + 1e-9 && (hour is null || h.Start >= hour.Start)) hour = h;
        return hour;
    }

    public string HourName(double serverTime) => HourAt(DayFraction(serverTime))?.Name ?? "";

    /// <summary>Night by the calendar's hours (Gloaming to Foredawn-and-Half), else by the dawn/dusk fractions.</summary>
    public bool IsNight(double serverTime)
    {
        double f = DayFraction(serverTime);
        return HourAt(f)?.IsNight ?? (f < 0.25 || f >= 0.875);
    }

    /// <summary>The month ("season" in the dat's naming) a day of the year falls in, e.g. "Morningthaw".</summary>
    public string MonthName(int dayOfYear)
    {
        SeasonName? month = null;
        foreach (var s in Calendar.Seasons)
            if (s.StartDay <= dayOfYear && (month is null || s.StartDay >= month.StartDay)) month = s;
        return month?.Name ?? "";
    }

    /// <summary>A readable date, e.g. "Morningthaw 1, 10 P.Y., Morntide-and-Half".</summary>
    public string Describe(double serverTime)
    {
        int day = DayOfYear(serverTime);
        var month = Calendar.Seasons.Where(s => s.StartDay <= day).MaxBy(s => s.StartDay);
        int dayOfMonth = day - (int)(month?.StartDay ?? 0) + 1;
        return $"{month?.Name} {dayOfMonth}, {Year(serverTime)} {Calendar.YearSpec}, {HourName(serverTime)}".Trim(' ', ',');
    }

    private static double Mod(double a, double b) => a - b * Math.Floor(a / b);
}
