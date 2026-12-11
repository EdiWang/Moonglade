using LiteBus.Queries.Abstractions;
using Moonglade.Features.Post;

namespace Moonglade.Features.Dashboard;

public record DashboardStats(
    int YesterdayViews,
    int ThisWeekViews,
    int ThisMonthViews,
    long ThisYearViews,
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

public record DashboardPublishedPost(
    Guid Id, string Title, DateTime DateUtc, string Slug, string RouteLink,
    int? TotalViews, int? ApprovedComments);

public record GetDashboardStatsQuery(
    DateTime? UtcNow = null, bool IncludeViews = true, bool IncludeComments = true) : IQuery<DashboardStats>;

public record DashboardViewCounts(int Yesterday, int ThisWeek, int ThisMonth, long ThisYear);

public record DashboardPostStatusCount(PostStatus Status, int Count);

public class GetDashboardStatsQueryHandler(BlogDbContext db) : IQueryHandler<GetDashboardStatsQuery, DashboardStats>
{
    public async Task<DashboardStats> HandleAsync(GetDashboardStatsQuery request, CancellationToken ct)
    {
        var todayUtc = DateOnly.FromDateTime(request.UtcNow ?? DateTime.UtcNow);
        var tomorrowUtc = todayUtc.AddDays(1);
        var yesterdayUtc = todayUtc.AddDays(-1);
        var weekStartUtc = todayUtc.AddDays(-GetDaysSinceMonday(todayUtc));
        var monthStartUtc = new DateOnly(todayUtc.Year, todayUtc.Month, 1);
        var yearStartUtc = new DateOnly(todayUtc.Year, 1, 1);
        var viewStartUtc = new[] { yesterdayUtc, weekStartUtc, yearStartUtc }.Min();

        var viewCounts = !request.IncludeViews ? null : await db.PostViewDaily.AsNoTracking()
            .Where(v => v.ViewDateUtc >= viewStartUtc && v.ViewDateUtc < tomorrowUtc)
            .GroupBy(_ => 1)
            .Select(g => new DashboardViewCounts(
                g.Sum(v => v.ViewDateUtc >= yesterdayUtc && v.ViewDateUtc < todayUtc ? v.ViewCount : 0),
                g.Sum(v => v.ViewDateUtc >= weekStartUtc ? v.ViewCount : 0),
                g.Sum(v => v.ViewDateUtc >= monthStartUtc ? v.ViewCount : 0),
                g.Sum(v => v.ViewDateUtc >= yearStartUtc ? (long)v.ViewCount : 0L)))
            .SingleOrDefaultAsync(ct);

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
            viewCounts?.Yesterday ?? 0,
            viewCounts?.ThisWeek ?? 0,
            viewCounts?.ThisMonth ?? 0,
            viewCounts?.ThisYear ?? 0,
            postCounts.GetValueOrDefault(PostStatus.Published),
            postCounts.GetValueOrDefault(PostStatus.Draft),
            scheduledCount,
            nextScheduledPost,
            categoryCount,
            tagCount,
            recentDrafts,
            recentPublishedPosts);
    }

    private static int GetDaysSinceMonday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;
}
