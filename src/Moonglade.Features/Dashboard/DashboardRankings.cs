using Moonglade.Features.Post;

namespace Moonglade.Features.Dashboard;

internal static class DashboardRankings
{
    public static async Task<DashboardReading> LoadAsync(BlogDbContext db, DashboardReading reading, CancellationToken ct)
    {
        var week = reading.Trends.Single(t => t.Days == 7).Current;
        var standard = reading.Trends.Single(t => t.Days == DashboardReading.DefaultDays).Current;
        var longest = reading.Trends.Single(t => t.Days == 90).Current;
        if (longest.Total is null or 0) return reading;

        var published = db.Post.AsNoTracking()
            .FilterByStatus(PostStatus.Published)
            .Where(p => p.PubDateUtc != null);

        // Aggregate all three overlapping windows in one scan. Fetch titles and routes only for the winners.
        var totals = await (
            from view in db.PostViewDaily.AsNoTracking()
            join post in published on view.PostId equals post.Id
            where view.ViewDateUtc >= longest.StartUtc && view.ViewDateUtc < longest.EndExclusiveUtc
            group view by new PostKey(post.Id, post.PubDateUtc.Value, post.IsOutdated) into g
            select new PostTotals(g.Key,
                g.Sum(v => v.ViewDateUtc >= week.StartUtc ? (long)v.ViewCount : 0L),
                g.Sum(v => v.ViewDateUtc >= standard.StartUtc ? (long)v.ViewCount : 0L),
                g.Sum(v => (long)v.ViewCount)))
            .ToListAsync(ct);

        var winners = reading.Trends.Select(trend =>
        {
            var scores = totals.Select(t => new Score(t.Post, t.ViewsFor(trend.Days)))
                .Where(s => s.Views > 0)
                .ToArray();
            return new Winners(trend, TopFive(scores), TopFive(scores.Where(s => s.Post.IsOutdated)));
        }).ToArray();

        var ids = winners.SelectMany(w => w.Popular.Concat(w.Outdated)).Select(s => s.Post.Id).Distinct().ToArray();
        if (ids.Length == 0) return reading;

        var links = await published.Where(p => ids.Contains(p.Id))
            .Select(p => new DashboardPostLink(p.Id, p.Title, p.PubDateUtc.Value, p.Slug, p.RouteLink))
            .ToDictionaryAsync(p => p.Id, ct);

        DashboardRankedPost[] Resolve(IEnumerable<Score> scores) => scores
            .Where(s => links.ContainsKey(s.Post.Id))
            .Select(s => new DashboardRankedPost(links[s.Post.Id], s.Views))
            .ToArray();

        return reading with
        {
            Trends = winners.Select(w => w.Trend with
            {
                Popular = Resolve(w.Popular),
                Outdated = Resolve(w.Outdated)
            }).ToArray()
        };
    }

    private static Score[] TopFive(IEnumerable<Score> scores) => scores
        .OrderByDescending(s => s.Views)
        .ThenByDescending(s => s.Post.PublishedUtc)
        .ThenBy(s => s.Post.Id)
        .Take(5)
        .ToArray();

    private sealed record PostKey(Guid Id, DateTime PublishedUtc, bool IsOutdated);
    private sealed record PostTotals(PostKey Post, long Week, long Standard, long Longest)
    {
        public long ViewsFor(int days) => days switch
        {
            7 => Week,
            DashboardReading.DefaultDays => Standard,
            90 => Longest,
            _ => throw new ArgumentOutOfRangeException(nameof(days))
        };
    }

    private readonly record struct Score(PostKey Post, long Views);
    private sealed record Winners(DashboardTrend Trend, Score[] Popular, Score[] Outdated);
}
