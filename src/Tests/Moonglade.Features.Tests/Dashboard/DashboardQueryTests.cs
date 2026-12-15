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
            CreatePost(PostStatus.Draft),
            CreatePost(PostStatus.Published, isDeleted: true));

        db.Category.AddRange(
            new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud" },
            new CategoryEntity { Id = 101, DisplayName = "Dev", Slug = "dev" });
        db.Tag.Add(new TagEntity { DisplayName = "Azure", NormalizedName = "azure" });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetDashboardStatsQueryHandler(db);

        var stats = await handler.HandleAsync(new GetDashboardStatsQuery(now), TestContext.Current.CancellationToken);

        Assert.Equal(3, stats.Reading.Yesterday);
        Assert.Equal(8, stats.Reading.ThisWeek);
        Assert.Equal(15, stats.Reading.ThisMonth);
        Assert.Equal(26, stats.Reading.ThisYear);
        Assert.Equal(2, stats.PublishedPostCount);
        Assert.Equal(2, stats.DraftPostCount);
        Assert.Equal(0, stats.ScheduledPostCount);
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
        var first = CreatePost(PostStatus.Draft, Guid.Parse("00000000-0000-0000-0000-000000000001"), "First");
        var tied = CreatePost(PostStatus.Draft, Guid.Parse("00000000-0000-0000-0000-000000000002"), "Tied");
        var later = CreatePost(PostStatus.Draft);
        var deleted = CreatePost(PostStatus.Draft, isDeleted: true);
        var draft = CreatePost(PostStatus.Draft);
        deleted.ScheduledPublishTimeUtc = due.AddDays(-1);
        first.ScheduledPublishTimeUtc = tied.ScheduledPublishTimeUtc = due;
        later.ScheduledPublishTimeUtc = due.AddDays(2);
        db.Post.AddRange(later, deleted, draft, CreatePost(PostStatus.Draft), tied, first);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var stats = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct);

        Assert.Equal(5, stats.DraftPostCount);
        Assert.Equal(3, stats.ScheduledPostCount);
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
        Assert.Null(stats.Reading.ThisYear);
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
        drafts.MinBy(p => p.Id)!.ScheduledPublishTimeUtc = date.AddDays(1);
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
            Id = Guid.NewGuid(),
            CommentContent = "Approved",
            IsApproved = true,
            CreateTimeUtc = date,
            Replies = [new CommentReplyEntity { Id = Guid.NewGuid(), ReplyContent = "Reply", CreateTimeUtc = date }]
        });
        post.Comments.Add(new CommentEntity { Id = Guid.NewGuid(), CommentContent = "Withdrawn", CreateTimeUtc = date });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var stats = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(date, views, comments), ct);

        Assert.Equal(views, stats.Reading is not null);
        Assert.Equal(views ? 7L : null, stats.Reading?.ThisYear);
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

        Assert.Equal(3, stats.Reading.Yesterday);
        Assert.Equal(15, stats.Reading.ThisWeek);
        Assert.Equal(7, stats.Reading.ThisMonth);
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

        Assert.Equal(3, stats.Reading.Yesterday);
        Assert.Equal(15, stats.Reading.ThisWeek);
        Assert.Equal(7, stats.Reading.ThisMonth);
        Assert.Equal(7, stats.Reading.ThisYear);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(28)]
    [InlineData(90)]
    public async Task Reading_UsesTwoCompleteUtcPeriodsIndependentOfCalendarTotals(int days)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var today = new DateOnly(2026, 1, 5);
        var now = today.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Utc);
        for (var i = 1; i <= 2 * days; i++)
        {
            db.PostViewDaily.Add(CreatePostViewDaily(today.AddDays(-i), i <= days ? 2 : 1));
        }

        db.PostViewDaily.AddRange(CreatePostViewDaily(today, 10), CreatePostViewDaily(today.AddDays(1), 999),
            CreatePostViewDaily(today.AddDays(-2 * days - 1), 100));
        await db.SaveChangesAsync(ct);

        var reading = (await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct)).Reading;

        Assert.Equal([7, 28, 90], reading.Trends.Select(t => t.Days));
        var trend = reading.Trends.Single(t => t.Days == days);
        Assert.Equal(new DashboardPeriod(today.AddDays(-days), today, days, 2L * days), trend.Current);
        Assert.Equal(new DashboardPeriod(today.AddDays(-2 * days), today.AddDays(-days), days, days), trend.Previous);
        Assert.Equal(days, trend.Change);
        Assert.Equal(today.AddDays(-days), trend.Daily[0].DateUtc);
        Assert.Equal(today.AddDays(-1), trend.Daily[^1].DateUtc);
        Assert.All(trend.Daily, d => Assert.Equal(2, d.Views));
        Assert.Equal(2, reading.Yesterday);
        Assert.Equal(10, reading.ThisWeek);
        Assert.Equal(18, reading.ThisMonth);
        Assert.Equal(18, reading.ThisYear);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9)]
    public async Task Reading_PreservesLeapDayAndRequiresBothCompletePeriodsForChange(int missingOffset)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var today = new DateOnly(2024, 3, 1);
        for (var i = 1; i <= 14; i++)
        {
            if (i != missingOffset) db.PostViewDaily.Add(CreatePostViewDaily(today.AddDays(-i), i == 2 ? 5 : 0));
        }

        await db.SaveChangesAsync(ct);
        var now = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var reading = (await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct)).Reading;
        var week = reading.Trends.Single(t => t.Days == 7);

        Assert.Equal(new DashboardDay(new DateOnly(2024, 2, 29), missingOffset == 1 ? null : 0), week.Daily[^1]);
        Assert.Equal(week.Daily[^1].Views, reading.Yesterday);
        Assert.Null(reading.ThisMonth);
        Assert.Equal(5, week.Current.Total);
        Assert.Equal(0, week.Previous.Total);
        Assert.Equal(missingOffset == 0 ? 5L : null, week.Change);
        Assert.Null(reading.Trends.Single(t => t.Days == 28).Previous.Total);
    }

    [Fact]
    public async Task Reading_AggregatesHistoricalRowsWithWideSumsAndPreservesMissingDates()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var now = new DateTime(2026, 12, 31, 8, 0, 0, DateTimeKind.Utc);
        var yesterday = DateOnly.FromDateTime(now).AddDays(-1);
        var recycled = CreatePost(PostStatus.Published, isDeleted: true);
        db.Post.Add(recycled);
        var historical = CreatePostViewDaily(yesterday, int.MaxValue);
        historical.PostId = recycled.Id;
        db.PostViewDaily.AddRange(historical, CreatePostViewDaily(yesterday, 42),
            CreatePostViewDaily(new DateOnly(2026, 1, 1), 8), CreatePostViewDaily(new DateOnly(2025, 12, 31), 99));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var reading = (await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct)).Reading;

        const long expected = (long)int.MaxValue + 42;
        Assert.Equal(expected, reading.Yesterday);
        Assert.Equal(expected, reading.ThisWeek);
        Assert.Equal(expected, reading.ThisMonth);
        Assert.Equal(expected + 8, reading.ThisYear);
        Assert.All(reading.Trends, trend =>
        {
            Assert.Equal(expected, trend.Current.Total);
            Assert.Equal(1, trend.Current.RecordedDays);
            Assert.Equal(expected, trend.Daily[^1].Views);
            Assert.Null(trend.Daily[0].Views);
            Assert.Null(trend.Previous.Total);
            Assert.Null(trend.Change);
        });
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Rankings_FilterOutdatedBeforeLimitingAndExcludeNonpublicPostsFromBothLists()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var now = new DateTime(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc);
        var posts = Enumerable.Range(0, 6)
            .Select(i => CreatePost(PostStatus.Published, Guid.NewGuid(), $"Article {i}", pubDateUtc: now.AddYears(-5)))
            .ToArray();
        posts[^1].IsOutdated = true;
        for (var i = 0; i < posts.Length; i++)
        {
            db.Post.Add(posts[i]);
            AddViews(posts[i], 60 - i * 10);
        }
        await db.SaveChangesAsync(ct);

        var handler = new GetDashboardStatsQueryHandler(db);
        var query = new GetDashboardStatsQuery(now);
        var initial = (await handler.HandleAsync(query, ct)).Reading.Trends.Single(t => t.Days == 7);
        Assert.Equal(210, initial.Current.Total);
        Assert.Equal(posts.Take(5).Select(p => p.Id), initial.Popular.Select(p => p.Post.Id));
        Assert.Equal([60L, 50L, 40L, 30L, 20L], initial.Popular.Select(p => p.Views));
        var last = Assert.Single(initial.Outdated);
        Assert.Equal(posts[^1].Id, last.Post.Id);
        Assert.Equal(10, last.Views);

        var recycled = CreatePost(PostStatus.Published, isDeleted: true);
        recycled.IsOutdated = true;
        db.Post.Add(recycled);
        AddViews(recycled, 100);
        await db.SaveChangesAsync(ct);
        var updated = (await handler.HandleAsync(query, ct)).Reading.Trends.Single(t => t.Days == 7);
        Assert.Equal(310, updated.Current.Total);
        Assert.Equal(initial.Popular.ToArray(), updated.Popular);
        Assert.Equal(initial.Outdated.ToArray(), updated.Outdated);

        foreach (var scheduled in new[] { false, true })
        {
            var hidden = CreatePost(PostStatus.Draft);
            if (scheduled) hidden.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
            hidden.IsOutdated = true;
            db.Post.Add(hidden);
            AddViews(hidden, 500);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var result = await handler.HandleAsync(query, ct);
        Assert.All(result.Reading.Trends, trend =>
        {
            Assert.Equal(initial.Popular.ToArray(), trend.Popular);
            Assert.Equal(initial.Outdated.ToArray(), trend.Outdated);
        });
        Assert.Empty(db.ChangeTracker.Entries());

        void AddViews(PostEntity post, int count) => db.PostViewDaily.Add(new PostViewDailyEntity
        {
            PostId = post.Id,
            ViewDateUtc = DateOnly.FromDateTime(now).AddDays(-1),
            ViewCount = count
        });
    }

    [Fact]
    public async Task Rankings_UseWidePeriodSumsAndExcludeMissingZeroTodayAndOutsideDates()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var now = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var today = DateOnly.FromDateTime(now);
        var posts = Enumerable.Range(0, 6).Select(_ => CreatePost(PostStatus.Published, pubDateUtc: now.AddYears(-1))).ToArray();
        db.Post.AddRange(posts);
        posts[1].IsOutdated = true;
        posts[2].IsOutdated = true;
        posts[3].IsOutdated = true;
        AddViews(0, 7, 10);
        AddViews(1, 8, 6);
        AddViews(1, 28, 8);
        AddViews(2, 29, int.MaxValue);
        AddViews(2, 90, 30);
        AddViews(3, 1, 0);
        AddViews(4, 91, 1000);
        AddViews(4, 0, 1000);
        AddViews(4, -1, 1000);
        db.PostView.Add(new PostViewEntity { PostId = posts[5].Id, ViewCount = 9999, BeginTimeUtc = now });
        await db.SaveChangesAsync(ct);

        var handler = new GetDashboardStatsQueryHandler(db);
        var reading = (await handler.HandleAsync(new GetDashboardStatsQuery(now), ct)).Reading;
        var week = reading.Trends.Single(t => t.Days == 7);
        var month = reading.Trends.Single(t => t.Days == 28);
        var quarter = reading.Trends.Single(t => t.Days == 90);
        Assert.Equal(posts[0].Id, Assert.Single(week.Popular).Post.Id);
        Assert.Empty(week.Outdated);
        Assert.Equal([14L, 10L], month.Popular.Select(p => p.Views));
        Assert.Equal(posts[1].Id, Assert.Single(month.Outdated).Post.Id);
        Assert.Equal(posts[2].Id, quarter.Popular[0].Post.Id);
        Assert.Equal((long)int.MaxValue + 30, quarter.Popular[0].Views);
        Assert.Equal(3, quarter.Popular.Count);
        Assert.Equal(quarter.Popular.Take(2), quarter.Outdated);
        Assert.Null((await handler.HandleAsync(new GetDashboardStatsQuery(now, IncludeViews: false), ct)).Reading);

        void AddViews(int index, int offset, int count) => db.PostViewDaily.Add(new PostViewDailyEntity
        {
            PostId = posts[index].Id,
            ViewDateUtc = today.AddDays(-offset),
            ViewCount = count
        });
    }

    [Fact]
    public async Task Rankings_BreakTiesByPublicationThenIdAndLimitBothLists()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var now = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        var posts = Enumerable.Range(0, 7)
            .Select(i => CreatePost(PostStatus.Published, pubDateUtc: now.AddDays(i == 0 ? -10 : -20)))
            .ToArray();
        foreach (var post in posts.Reverse())
        {
            post.IsOutdated = true;
            db.Post.Add(post);
            db.PostViewDaily.Add(new PostViewDailyEntity
            {
                PostId = post.Id,
                ViewDateUtc = DateOnly.FromDateTime(now).AddDays(-1),
                ViewCount = 10
            });
        }
        await db.SaveChangesAsync(ct);
        var expected = posts.Skip(1).Select(p => p.Id).Order().Prepend(posts[0].Id).Take(5).ToArray();

        var result = await new GetDashboardStatsQueryHandler(db).HandleAsync(new GetDashboardStatsQuery(now), ct);
        Assert.All(result.Reading.Trends, trend =>
        {
            Assert.Equal(expected, trend.Popular.Select(p => p.Post.Id));
            Assert.Equal(expected, trend.Outdated.Select(p => p.Post.Id));
        });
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
