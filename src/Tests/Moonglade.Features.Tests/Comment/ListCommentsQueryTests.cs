using Moonglade.Data;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Comment;

namespace Moonglade.Features.Tests.Comment;

public class ListCommentsQueryTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_DefaultSort_ReturnsNewestCommentsFirst()
    {
        using var db = CreateDbContext();
        await SeedCommentsAsync(db);
        var handler = new ListCommentsQueryHandler(db);

        var result = await handler.HandleAsync(new ListCommentsQuery(10, 1, new CommentFilter()), TestContext.Current.CancellationToken);

        Assert.Collection(result,
            c => Assert.Equal("Newest", c.Username),
            c => Assert.Equal("Oldest", c.Username));
    }

    [Fact]
    public async Task HandleAsync_SortAscending_ReturnsOldestCommentsFirst()
    {
        using var db = CreateDbContext();
        await SeedCommentsAsync(db);
        var handler = new ListCommentsQueryHandler(db);

        var filter = new CommentFilter(SortBy: "createTimeUtc", SortDescending: false);
        var result = await handler.HandleAsync(new ListCommentsQuery(10, 1, filter), TestContext.Current.CancellationToken);

        Assert.Collection(result,
            c => Assert.Equal("Oldest", c.Username),
            c => Assert.Equal("Newest", c.Username));
    }

    [Fact]
    public async Task InboxSearch_MatchesAuthorBodyAndTitleCaseInsensitivelyAndTreatsWildcardsAsText()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var date = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var post = new PostEntity { Id = Guid.NewGuid(), Title = "Ordinary article", CreateTimeUtc = date };
        var titleMatch = new PostEntity { Id = Guid.NewGuid(), Title = @"Title STaGe%_[\ test", CreateTimeUtc = date };
        db.Post.AddRange(post, titleMatch);
        var author = AddComment(db, post.Id, date, @"Reader STaGe%_[\", "Question");
        var body = AddComment(db, post.Id, date, null, @"Text STaGe%_[\ here");
        var title = AddComment(db, titleMatch.Id, date, "Reader", "Question", isApproved: true);
        AddComment(db, post.Id, date, "Reader", @"Text StageZZ[\ here");
        await db.SaveChangesAsync(ct);

        var filter = new CommentFilter { Search = @" stage%_[\ " };
        var rows = await new ListCommentsQueryHandler(db).HandleAsync(new ListCommentsQuery(10, 1, filter), ct);
        var counts = await new CountCommentStatusesQueryHandler(db).HandleAsync(new CountCommentStatusesQuery(filter), ct);

        Assert.Equal(new[] { author, body, title }.Order(), rows.Select(c => c.Id).Order());
        Assert.Equal(new CommentStatusCounts(1, 2), counts);

        var empty = await new CountCommentStatusesQueryHandler(db)
            .HandleAsync(new CountCommentStatusesQuery(filter with { Search = "missing" }), ct);
        Assert.Equal(new CommentStatusCounts(0, 0), empty);
    }

    [Fact]
    public async Task InboxFilters_ApplyToRowsAndCountsWithInclusiveDatesAndStablePaging()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var start = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(1);
        var post = new PostEntity
        {
            Id = Guid.NewGuid(),
            Title = "Duplicate title",
            CreateTimeUtc = start,
            PostStatus = PostStatus.Published,
            RouteLink = "2026/11/1/first"
        };
        var recycled = new PostEntity
        {
            Id = Guid.NewGuid(),
            Title = post.Title,
            CreateTimeUtc = start,
            IsDeleted = true,
            PostStatus = PostStatus.Published,
            RouteLink = "2026/11/1/second"
        };
        db.Post.AddRange(post, recycled);
        const string reader = "Reader";
        const string body = "Shared feedback";
        var first = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("10000000-0000-0000-0000-000000000002");
        AddComment(db, post.Id, end, reader, body, isApproved: true, id: second);
        AddComment(db, post.Id, end, reader, body, isApproved: true, id: first);
        var unpublished = AddComment(db, post.Id, start, reader, body);
        var otherPost = AddComment(db, recycled.Id, end, reader, body);
        AddComment(db, post.Id, start.AddTicks(-1), reader, body);
        AddComment(db, post.Id, end.AddTicks(1), reader, body);
        AddComment(db, post.Id, start, "Different author", body);
        AddComment(db, post.Id, start, reader, "Different content");
        AddComment(db, post.Id, start, reader, body, email: "different@example.invalid");
        await db.SaveChangesAsync(ct);

        var filter = new CommentFilter(reader, "@example.test", "Shared", start, end)
        {
            Search = "DUPLICATE",
            PostId = post.Id,
            IsApproved = true
        };
        var list = new ListCommentsQueryHandler(db);
        var counts = await new CountCommentStatusesQueryHandler(db).HandleAsync(new CountCommentStatusesQuery(filter), ct);
        Assert.Equal(new CommentStatusCounts(2, 1), counts);
        Assert.Equal(3, counts.All);
        var firstPage = Assert.Single(await list.HandleAsync(new ListCommentsQuery(1, 1, filter), ct));
        var secondPage = Assert.Single(await list.HandleAsync(new ListCommentsQuery(1, 2, filter), ct));
        Assert.Equal(first, firstPage.Id);
        Assert.Equal(second, secondPage.Id);
        Assert.Equal(post.Id, firstPage.PostId);
        Assert.Equal(post.RouteLink, firstPage.PublicPostRoute);

        var oldestFirst = await list.HandleAsync(new ListCommentsQuery(10, 1,
            filter with { SortDescending = false, IsApproved = null }), ct);
        Assert.Equal(new[] { unpublished, first, second }, oldestFirst.Select(c => c.Id));
        var recycledRow = Assert.Single(await list.HandleAsync(new ListCommentsQuery(10, 1,
            filter with { PostId = recycled.Id, IsApproved = false }), ct));
        Assert.Equal(otherPost, recycledRow.Id);
        Assert.Equal(recycled.Id, recycledRow.PostId);
        Assert.Null(recycledRow.PublicPostRoute);
    }

    [Fact]
    public async Task ArticleLookup_PagesSameTitleArticlesWithCommentsAndIncludesWithdrawnArticles()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDbContext();
        var utc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var firstId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var secondId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        db.Post.AddRange(
            new PostEntity
            {
                Id = secondId,
                Title = "Shared title",
                Slug = "would-be-public",
                CreateTimeUtc = utc,
                RouteLink = "2026/11/1/would-be-public",
                PostStatus = PostStatus.Published,
                IsDeleted = true
            },
            new PostEntity
            {
                Id = firstId,
                Title = "Shared title",
                Slug = "public-article",
                CreateTimeUtc = utc,
                RouteLink = "2026/11/1/public-article",
                PostStatus = PostStatus.Published
            },
            new PostEntity { Id = Guid.NewGuid(), Title = "Shared title", CreateTimeUtc = utc });
        AddComment(db, firstId, utc, "Reader", "Feedback");
        AddComment(db, secondId, utc, "Reader", "Feedback");
        await db.SaveChangesAsync(ct);

        var handler = new ListCommentArticlesQueryHandler(db);
        var (first, total) = await handler.HandleAsync(new ListCommentArticlesQuery(1, 1, "SHARED"), ct);
        var (second, _) = await handler.HandleAsync(new ListCommentArticlesQuery(1, 2, "SHARED"), ct);
        Assert.Equal(2, total);
        Assert.Equal(new CommentArticle(firstId, "Shared title", "public-article", true), Assert.Single(first));
        Assert.Equal(new CommentArticle(secondId, "Shared title", "would-be-public", false), Assert.Single(second));

        var (slugMatches, slugCount) = await handler.HandleAsync(new ListCommentArticlesQuery(5, 1, "WOULD-BE"), ct);
        Assert.Equal(1, slugCount);
        Assert.Equal(secondId, Assert.Single(slugMatches).Id);
    }

    private static Guid AddComment(BlogDbContext db, Guid postId, DateTime utc, string? author, string body,
        bool isApproved = false, Guid? id = null, string email = "reader@example.test")
    {
        var comment = new CommentEntity
        {
            Id = id ?? Guid.NewGuid(),
            PostId = postId,
            Username = author,
            CommentContent = body,
            CreateTimeUtc = utc,
            IsApproved = isApproved,
            Email = email
        };
        db.Comment.Add(comment);
        return comment.Id;
    }

    private static async Task SeedCommentsAsync(BlogDbContext db)
    {
        var postId = Guid.NewGuid();
        db.Post.Add(new PostEntity
        {
            Id = postId,
            Title = "Test Post",
            CreateTimeUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        db.Comment.AddRange(
            new CommentEntity
            {
                Id = Guid.NewGuid(),
                PostId = postId,
                Username = "Oldest",
                Email = "oldest@example.com",
                IPAddress = "127.0.0.1",
                CommentContent = "Oldest comment",
                CreateTimeUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            new CommentEntity
            {
                Id = Guid.NewGuid(),
                PostId = postId,
                Username = "Newest",
                Email = "newest@example.com",
                IPAddress = "127.0.0.1",
                CommentContent = "Newest comment",
                CreateTimeUtc = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc)
            });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
