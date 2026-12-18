namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// Dereth's calendar from the server clock: a day is 7620 seconds of 16 named hours, a month 30
/// days, a year 12 months, counted from 10 P.Y. The clock starts at Morntide-and-Half of Morningthaw 1
/// (as ACE keeps it). Daytime here is Dawnsong through Warmtide-and-Half (hours 4-11), night the other eight.
/// </summary>
public readonly record struct GameCalendar
{
    public const double DayTicks = 7620, HourTicks = DayTicks / 16, MonthTicks = DayTicks * 30, YearTicks = MonthTicks * 12;
    private const double Start = 7 * HourTicks; // Morntide-and-Half
    private const int FirstYear = 10, DayStarts = 4, NightStarts = 12;

    private static readonly string[] Months =
        ["Morningthaw", "Solclaim", "Seedsow", "Leafdawning", "Verdantine", "Thistledown", "Harvestgain", "Leaficull", "Frostfell", "Snowreap", "Coldeve", "Wintersebb"];

    private static readonly string[] Hours =
    [
        "Darktide", "Darktide-and-Half", "Foredawn", "Foredawn-and-Half", "Dawnsong", "Dawnsong-and-Half", "Morntide", "Morntide-and-Half",
        "Midsong", "Midsong-and-Half", "Warmtide", "Warmtide-and-Half", "Evensong", "Evensong-and-Half", "Gloaming", "Gloaming-and-Half",
    ];

    public GameCalendar(double serverTime)
    {
        Ticks = double.IsFinite(serverTime) ? Math.Max(0, serverTime) : 0;
        Known = double.IsFinite(serverTime);
        double t = Ticks + Start;
        Year = FirstYear + (int)(t / YearTicks);
        double inYear = t % YearTicks;
        Month = (int)(inYear / MonthTicks) + 1;
        Day = (int)(inYear % MonthTicks / DayTicks) + 1;
        double inDay = t % DayTicks;
        Hour = (int)(inDay / HourTicks);
        IsDay = Hour is >= DayStarts and < NightStarts;
        double next = IsDay ? NightStarts * HourTicks : (Hour >= NightStarts ? DayTicks + DayStarts * HourTicks : DayStarts * HourTicks);
        double untilChange = (next - inDay) / 60.0;
        MinutesUntilDay = IsDay ? 0 : untilChange;
        MinutesUntilNight = IsDay ? untilChange : 0;
    }

    public bool Known { get; }
    public double Ticks { get; }
    public int Year { get; }
    /// <summary>1-12.</summary>
    public int Month { get; }
    /// <summary>1-30.</summary>
    public int Day { get; }
    /// <summary>0-15 (Darktide is 0).</summary>
    public int Hour { get; }
    public bool IsDay { get; }
    /// <summary>Real minutes until daytime starts (0 by day).</summary>
    public double MinutesUntilDay { get; }
    /// <summary>Real minutes until night starts (0 by night).</summary>
    public double MinutesUntilNight { get; }

    public static string MonthName(int month) => month is >= 1 and <= 12 ? Months[month - 1] : "";
    public static string HourName(int hour) => hour is >= 0 and < 16 ? Hours[hour] : "";
}
