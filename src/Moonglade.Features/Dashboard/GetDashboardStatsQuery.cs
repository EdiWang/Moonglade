using LiteBus.Queries.Abstractions;
using Moonglade.Features.Post;

namespace Moonglade.Features.Dashboard;

public record DashboardStats(
    DashboardReading Reading,
    int PublishedPostCount,
    int DraftPostCount,
    int ScheduledPostCount,
    DashboardScheduledPost NextScheduledPost,
    int CategoryCount,
    int TagCount,
    IReadOnlyList<DashboardRecentPost> RecentDrafts,
    IReadOnlyList<DashboardPublishedPost> RecentPublishedPosts);

public record DashboardScheduledPost(string Title, DateTime PublishTimeUtc);

public record DashboardRecentPost(Guid Id, string Title, DateTime DateUtc);

public record DashboardPostLink(Guid Id, string Title, DateTime DateUtc, string Slug, string RouteLink);

public record DashboardRankedPost(DashboardPostLink Post, long Views);

public record DashboardPublishedPost(
    Guid Id, string Title, DateTime DateUtc, string Slug, string RouteLink,
    int? TotalViews, int? ApprovedComments) : DashboardPostLink(Id, Title, DateUtc, Slug, RouteLink);

public record GetDashboardStatsQuery(
    DateTime? UtcNow = null, bool IncludeViews = true, bool IncludeComments = true) : IQuery<DashboardStats>;

public record DashboardPostStatusCount(PostStatus Status, int Count);

public class GetDashboardStatsQueryHandler(BlogDbContext db) : IQueryHandler<GetDashboardStatsQuery, DashboardStats>
{
    public async Task<DashboardStats> HandleAsync(GetDashboardStatsQuery request, CancellationToken ct)
    {
        var todayUtc = DateOnly.FromDateTime(request.UtcNow ?? DateTime.UtcNow);
        var reading = request.IncludeViews ? await GetReadingAsync(todayUtc, ct) : null;

        var postCounts = await db.Post.AsNoTracking()
            .Where(p => !p.IsDeleted)
            .GroupBy(p => p.PostStatus)
            .Select(g => new DashboardPostStatusCount(g.Key, g.Count()))
            .ToDictionaryAsync(g => g.Status, g => g.Count, ct);

        var scheduledCount = postCounts.GetValueOrDefault(PostStatus.Scheduled);
        var nextScheduledPost = scheduledCount == 0 ? null : await db.Post.AsNoTracking()
            .FilterByStatus(PostStatus.Scheduled)
            .Where(p => p.ScheduledPublishTimeUtc != null)
            .OrderBy(p => p.ScheduledPublishTimeUtc)
            .ThenBy(p => p.Id)
            .Select(p => new DashboardScheduledPost(p.Title, p.ScheduledPublishTimeUtc.GetValueOrDefault()))
            .FirstOrDefaultAsync(ct);

        var categoryCount = await db.Category.CountAsync(ct);
        var tagCount = await db.Tag.CountAsync(ct);

        var recentDrafts = await db.Post.AsNoTracking()
            .Where(p => !p.IsDeleted && p.PostStatus == PostStatus.Draft)
            .OrderByDescending(p => p.LastModifiedUtc ?? p.CreateTimeUtc)
            .ThenBy(p => p.Id)
            .Take(3)
            .Select(p => new DashboardRecentPost(
                p.Id,
                p.Title,
                p.LastModifiedUtc ?? p.CreateTimeUtc))
            .ToListAsync(ct);

        var recentPublishedPosts = await db.Post.AsNoTracking()
            .Where(p => !p.IsDeleted && p.PostStatus == PostStatus.Published && p.PubDateUtc != null)
            .OrderByDescending(p => p.PubDateUtc)
            .ThenBy(p => p.Id)
            .Take(5)
            .Select(p => new DashboardPublishedPost(
                p.Id,
                p.Title,
                p.PubDateUtc.GetValueOrDefault(),
                p.Slug,
                p.RouteLink,
                request.IncludeViews
                    ? db.PostView.Where(v => v.PostId == p.Id).Select(v => (int?)v.ViewCount).FirstOrDefault()
                    : null,
                request.IncludeComments ? p.Comments.Count(c => c.IsApproved) : null))
            .ToListAsync(ct);

        return new DashboardStats(
            reading,
            postCounts.GetValueOrDefault(PostStatus.Published),
            postCounts.GetValueOrDefault(PostStatus.Draft),
            scheduledCount,
            nextScheduledPost,
            categoryCount,
            tagCount,
            recentDrafts,
            recentPublishedPosts);
    }

    private async Task<DashboardReading> GetReadingAsync(DateOnly todayUtc, CancellationToken ct)
    {
        var yearStart = new DateOnly(todayUtc.Year, 1, 1);
        var previousStart = todayUtc.AddDays(-2 * DashboardReading.Periods.Max());
        var start = yearStart < previousStart ? yearStart : previousStart;
        var daily = await db.PostViewDaily.AsNoTracking()
            .Where(v => v.ViewDateUtc >= start && v.ViewDateUtc <= todayUtc)
            .GroupBy(v => v.ViewDateUtc)
            .Select(g => new DailyTotal(g.Key, g.Sum(v => (long)v.ViewCount)))
            .ToDictionaryAsync(v => v.Date, v => v.Views, ct);

        var reading = DashboardReading.Create(todayUtc, daily);
        return await DashboardRankings.LoadAsync(db, reading, ct);
    }

    private sealed record DailyTotal(DateOnly Date, long Views);
}
