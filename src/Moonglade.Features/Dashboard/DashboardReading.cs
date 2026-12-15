namespace Moonglade.Features.Dashboard;

public record DashboardReading(
    long? Yesterday, long? ThisWeek, long? ThisMonth, long? ThisYear,
    IReadOnlyList<DashboardTrend> Trends)
{
    public const int DefaultDays = 28;
    public static IReadOnlyList<int> Periods { get; } = Array.AsReadOnly<int>([7, DefaultDays, 90]);

    internal static DashboardReading Create(DateOnly todayUtc, IReadOnlyDictionary<DateOnly, long> daily)
    {
        DashboardPeriod Period(DateOnly start, DateOnly end)
        {
            var values = daily.Where(pair => pair.Key >= start && pair.Key < end)
                .Select(pair => pair.Value).ToArray();
            return new DashboardPeriod(start, end, values.Length, values.Length == 0 ? null : values.Sum());
        }

        var tomorrow = todayUtc.AddDays(1);
        var monday = todayUtc.AddDays(-(((int)todayUtc.DayOfWeek + 6) % 7));
        var trends = Periods.Select(days =>
        {
            var start = todayUtc.AddDays(-days);
            var series = Enumerable.Range(0, days).Select(i =>
            {
                var date = start.AddDays(i);
                return new DashboardDay(date, daily.TryGetValue(date, out var views) ? views : null);
            }).ToArray();

            return new DashboardTrend(Period(start, todayUtc), Period(start.AddDays(-days), start), series);
        }).ToArray();

        return new DashboardReading(
            Period(todayUtc.AddDays(-1), todayUtc).Total,
            Period(monday, tomorrow).Total,
            Period(new DateOnly(todayUtc.Year, todayUtc.Month, 1), tomorrow).Total,
            Period(new DateOnly(todayUtc.Year, 1, 1), tomorrow).Total,
            trends);
    }
}

public record DashboardDay(DateOnly DateUtc, long? Views);

public record DashboardPeriod(DateOnly StartUtc, DateOnly EndExclusiveUtc, int RecordedDays, long? Total);

public record DashboardTrend(DashboardPeriod Current, DashboardPeriod Previous, IReadOnlyList<DashboardDay> Daily)
{
    public IReadOnlyList<DashboardRankedPost> Popular { get; init; } = [];
    public IReadOnlyList<DashboardRankedPost> Outdated { get; init; } = [];
    public int Days => Daily.Count;
    public long? Change => Current.RecordedDays == Days && Previous.RecordedDays == Days
        ? Current.Total - Previous.Total
        : null;
}
