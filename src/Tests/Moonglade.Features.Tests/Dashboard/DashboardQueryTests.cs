using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Dashboard;

namespace Moonglade.Features.Tests.Dashboard;

public class DashboardQueryTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task GetDashboardStatsQuery_ReturnsViewPostAndTaxonomyCounts()
    {
        using var db = CreateDbContext();
        var now = new DateTime(2024, 4, 17, 8, 0, 0, DateTimeKind.Utc);

        db.PostViewDaily.AddRange(
            CreatePostViewDaily(new DateOnly(2024, 4, 16), 3),
            CreatePostViewDaily(new DateOnly(2024, 4, 15), 5),
            CreatePostViewDaily(new DateOnly(2024, 4, 1), 7),
            CreatePostViewDaily(new DateOnly(2024, 3, 31), 11));

        db.Post.AddRange(
            CreatePost(PostStatus.Published),
            CreatePost(PostStatus.Published),
            CreatePost(PostStatus.Draft),
            CreatePost(PostStatus.Scheduled),
            CreatePost(PostStatus.Published, isDeleted: true));

        db.Category.AddRange(
            new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud" },
            new CategoryEntity { Id = 101, DisplayName = "Dev", Slug = "dev" });
        db.Tag.Add(new TagEntity { DisplayName = "Azure", NormalizedName = "azure" });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetDashboardStatsQueryHandler(db);

        var stats = await handler.HandleAsync(new GetDashboardStatsQuery(now), TestContext.Current.CancellationToken);

        Assert.Equal(3, stats.YesterdayViews);
        Assert.Equal(8, stats.ThisWeekViews);
        Assert.Equal(15, stats.ThisMonthViews);
        Assert.Equal(26, stats.ThisYearViews);
        Assert.Equal(2, stats.PublishedPostCount);
        Assert.Equal(1, stats.DraftPostCount);
        Assert.Equal(1, stats.ScheduledPostCount);
        Assert.Null(stats.NextScheduledPost);
        Assert.Equal(2, stats.CategoryCount);
        Assert.Equal(1, stats.TagCount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task NextScheduledPost_UsesEarliestEligibleTimeIncludingOverduePosts(int dayOffset)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var now = new DateTime(2026, 1, 31, 23, 30, 0, DateTimeKind.Utc);
        var due = now.AddDays(dayOffset);
        var first = CreatePost(PostStatus.Scheduled, Guid.Parse("00000000-0000-0000-0000-000000000001"), "First");
        var tied = CreatePost(PostStatus.Scheduled, Guid.Parse("00000000-0000-0000-0000-000000000002"), "Tied");
        var later = CreatePost(PostStatus.Scheduled);
        var deleted = CreatePost(PostStatus.Scheduled, isDeleted: true);
        var draft = CreatePost(PostStatus.Draft);
        deleted.ScheduledPublishTimeUtc = draft.ScheduledPublishTimeUtc = due.AddDays(-1);
        first.ScheduledPublishTimeUtc = tied.ScheduledPublishTimeUtc = due;
        later.ScheduledPublishTimeUtc = due.AddDays(2);
        db.Post.AddRange(later, deleted, draft, CreatePost(PostStatus.Scheduled), tied, first);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var stats = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct);

        Assert.Equal(4, stats.ScheduledPostCount);
        Assert.Equal(new DashboardScheduledPost("First", due), stats.NextScheduledPost);
        Assert.Equal(DateTimeKind.Utc, stats.NextScheduledPost.PublishTimeUtc.Kind);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetDashboardStatsQuery_ReturnsRecentDraftsAndPublishedPosts()
    {
        using var db = CreateDbContext();

        var oldDraftId = Guid.NewGuid();
        var newDraftId = Guid.NewGuid();
        var newestDraftId = Guid.NewGuid();
        var oldPublishedId = Guid.NewGuid();
        var newPublishedId = Guid.NewGuid();
        var newestPublishedId = Guid.NewGuid();

        db.Post.AddRange(
            CreatePost(PostStatus.Draft, oldDraftId, "Old Draft", createTimeUtc: new DateTime(2024, 4, 1, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Draft, newDraftId, "New Draft", lastModifiedUtc: new DateTime(2024, 4, 3, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Draft, newestDraftId, "Newest Draft", lastModifiedUtc: new DateTime(2024, 4, 4, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Draft, Guid.NewGuid(), "Deleted Draft", isDeleted: true, lastModifiedUtc: new DateTime(2024, 4, 5, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Published, oldPublishedId, "Old Published", pubDateUtc: new DateTime(2024, 4, 1, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Published, newPublishedId, "New Published", pubDateUtc: new DateTime(2024, 4, 3, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Published, newestPublishedId, "Newest Published", pubDateUtc: new DateTime(2024, 4, 4, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(PostStatus.Published, Guid.NewGuid(), "Deleted Published", isDeleted: true, pubDateUtc: new DateTime(2024, 4, 5, 0, 0, 0, DateTimeKind.Utc)));

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetDashboardStatsQueryHandler(db);

        var stats = await handler.HandleAsync(new GetDashboardStatsQuery(), TestContext.Current.CancellationToken);

        Assert.Equal([newestDraftId, newDraftId, oldDraftId], stats.RecentDrafts.Select(p => p.Id));
        Assert.Equal(0, stats.ThisYearViews);
        Assert.Equal("Newest Draft", stats.RecentDrafts[0].Title);
        Assert.Equal(new DateTime(2024, 4, 4, 0, 0, 0, DateTimeKind.Utc), stats.RecentDrafts[0].DateUtc);
        Assert.Equal([newestPublishedId, newPublishedId, oldPublishedId], stats.RecentPublishedPosts.Select(p => p.Id));
        Assert.Equal("Newest Published", stats.RecentPublishedPosts[0].Title);
        Assert.Equal(new DateTime(2024, 4, 4, 0, 0, 0, DateTimeKind.Utc), stats.RecentPublishedPosts[0].DateUtc);
    }

    [Fact]
    public async Task RecentPosts_LimitEachListAfterBreakingDateTies()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var date = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var drafts = Enumerable.Range(0, 4).Select(_ => CreatePost(PostStatus.Draft, createTimeUtc: date)).ToArray();
        var posts = Enumerable.Range(0, 6).Select(_ => CreatePost(PostStatus.Published, pubDateUtc: date)).ToArray();
        db.Post.AddRange(drafts.OrderByDescending(p => p.Id));
        db.Post.AddRange(posts.OrderByDescending(p => p.Id));
        db.Post.Add(CreatePost(PostStatus.Scheduled));
        await db.SaveChangesAsync(ct);

        var stats = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(date), ct);

        Assert.Equal(4, stats.DraftPostCount);
        Assert.Equal(6, stats.PublishedPostCount);
        Assert.Equal(drafts.Select(p => p.Id).Order().Take(3), stats.RecentDrafts.Select(p => p.Id));
        Assert.Equal(posts.Select(p => p.Id).Order().Take(5), stats.RecentPublishedPosts.Select(p => p.Id));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task RecentPosts_UseCumulativeViewsAndApprovedParentCommentsWhenEnabled(bool views, bool comments)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var date = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var post = CreatePost(PostStatus.Published, pubDateUtc: date);
        var other = CreatePost(PostStatus.Published, pubDateUtc: date.AddDays(-1));
        db.Post.AddRange(post, other);
        db.PostView.Add(new PostViewEntity { PostId = post.Id, ViewCount = 342, RequestCount = 890, BeginTimeUtc = date });
        db.PostViewDaily.Add(new PostViewDailyEntity { PostId = post.Id, ViewDateUtc = DateOnly.FromDateTime(date), ViewCount = 7 });
        post.Comments.Add(new CommentEntity
        {
            Id = Guid.NewGuid(), CommentContent = "Approved", IsApproved = true, CreateTimeUtc = date,
            Replies = [new CommentReplyEntity { Id = Guid.NewGuid(), ReplyContent = "Reply", CreateTimeUtc = date }]
        });
        post.Comments.Add(new CommentEntity { Id = Guid.NewGuid(), CommentContent = "Withdrawn", CreateTimeUtc = date });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var stats = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(date, views, comments), ct);

        Assert.Equal(views ? 7 : 0, stats.ThisYearViews);
        var first = stats.RecentPublishedPosts[0];
        Assert.Equal(post.Id, first.Id);
        Assert.Equal(views ? 342 : null, first.TotalViews);
        Assert.Equal(comments ? 1 : null, first.ApprovedComments);
        var second = stats.RecentPublishedPosts[1];
        Assert.Equal(other.Id, second.Id);
        Assert.Null(second.TotalViews);
        Assert.Equal(comments ? 0 : null, second.ApprovedComments);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task GetDashboardStatsQuery_IncludesPreviousMonthViewsInCurrentWeek()
    {
        using var db = CreateDbContext();
        var now = new DateTime(2024, 5, 1, 8, 0, 0, DateTimeKind.Utc);

        db.PostViewDaily.AddRange(
            CreatePostViewDaily(new DateOnly(2024, 4, 29), 5),
            CreatePostViewDaily(new DateOnly(2024, 4, 30), 3),
            CreatePostViewDaily(new DateOnly(2024, 5, 1), 7),
            CreatePostViewDaily(new DateOnly(2024, 4, 28), 11));

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetDashboardStatsQueryHandler(db);

        var stats = await handler.HandleAsync(new GetDashboardStatsQuery(now), TestContext.Current.CancellationToken);

        Assert.Equal(3, stats.YesterdayViews);
        Assert.Equal(15, stats.ThisWeekViews);
        Assert.Equal(7, stats.ThisMonthViews);
    }

    [Fact]
    public async Task GetDashboardStatsQuery_OnlyCountsCurrentYearThroughTodayInYearlyViews()
    {
        using var db = CreateDbContext();
        var now = new DateTime(2025, 1, 1, 8, 0, 0, DateTimeKind.Utc);

        db.PostViewDaily.AddRange(
            CreatePostViewDaily(new DateOnly(2024, 12, 30), 5),
            CreatePostViewDaily(new DateOnly(2024, 12, 31), 3),
            CreatePostViewDaily(new DateOnly(2025, 1, 1), 7),
            CreatePostViewDaily(new DateOnly(2025, 1, 2), 11));

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetDashboardStatsQueryHandler(db);

        var stats = await handler.HandleAsync(new GetDashboardStatsQuery(now), TestContext.Current.CancellationToken);

        Assert.Equal(3, stats.YesterdayViews);
        Assert.Equal(15, stats.ThisWeekViews);
        Assert.Equal(7, stats.ThisMonthViews);
        Assert.Equal(7, stats.ThisYearViews);
    }

    private static PostViewDailyEntity CreatePostViewDaily(DateOnly dateUtc, int viewCount) =>
        new()
        {
            PostId = Guid.NewGuid(),
            ViewDateUtc = dateUtc,
            ViewCount = viewCount
        };

    private static PostEntity CreatePost(
        PostStatus status,
        bool isDeleted = false,
        DateTime? pubDateUtc = null,
        DateTime? createTimeUtc = null,
        DateTime? lastModifiedUtc = null) =>
        CreatePost(status, Guid.NewGuid(), "Test Post", isDeleted, pubDateUtc, createTimeUtc, lastModifiedUtc);

    private static PostEntity CreatePost(
        PostStatus status,
        Guid id,
        string title,
        bool isDeleted = false,
        DateTime? pubDateUtc = null,
        DateTime? createTimeUtc = null,
        DateTime? lastModifiedUtc = null) =>
        new()
        {
            Id = id,
            Title = title,
            Slug = Guid.NewGuid().ToString("N"),
            Author = "Author",
            PostContent = "Content",
            CommentEnabled = true,
            CreateTimeUtc = createTimeUtc ?? DateTime.UtcNow.AddDays(-1),
            LastModifiedUtc = lastModifiedUtc,
            ContentAbstract = "Abstract",
            ContentLanguageCode = "en-us",
            IsFeedIncluded = true,
            PubDateUtc = status == PostStatus.Published ? pubDateUtc ?? DateTime.UtcNow.AddDays(-1) : null,
            PostStatus = status,
            IsDeleted = isDeleted,
            RouteLink = status == PostStatus.Published ? "2024/4/17/test-post" : null,
            ContentType = "html"
        };
}
