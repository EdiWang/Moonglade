using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Tag;

namespace Moonglade.Features.Tests.Tag;

public class TagQueryTests : IAsyncLifetime
{
    private readonly BlogDbContext _db = new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseSqlite("Data Source=:memory:")
        .Options);

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await _db.Database.OpenConnectionAsync(ct);
        await _db.Database.EnsureCreatedAsync(ct);

        var draft = new TagEntity { DisplayName = "Draft", NormalizedName = "draft" };
        var deleted = new TagEntity { DisplayName = "Deleted", NormalizedName = "deleted" };
        var mixed = new TagEntity { DisplayName = "Mixed", NormalizedName = "mixed" };
        var visible = new TagEntity { DisplayName = "Public", NormalizedName = "public" };
        _db.Tag.Add(new TagEntity { DisplayName = "Unused", NormalizedName = "unused" });

        // Total links rank draft (4) and mixed (3) ahead of public (2).
        AddPost("first", PostStatus.Published, false, visible, mixed);
        AddPost("second", PostStatus.Published, false, visible);
        AddPost("removed", PostStatus.Published, true, deleted, mixed);
        AddPost("draft-one", PostStatus.Draft, false, draft, mixed);
        AddPost("draft-two", PostStatus.Draft, false, draft);
        AddPost("draft-three", PostStatus.Draft, false, draft);
        AddPost("draft-four", PostStatus.Draft, false, draft);
        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task ListTagsQuery_ReturnsOnlyVisibleTags()
    {
        var tags = await new ListTagsQueryHandler(_db)
            .HandleAsync(new ListTagsQuery(), TestContext.Current.CancellationToken);

        Assert.Equal(["mixed", "public"], tags.Select(t => t.NormalizedName).Order());
    }

    [Fact]
    public async Task GetTagCountListQuery_CountsOnlyVisiblePosts()
    {
        var tags = await new GetTagCountListQueryHandler(_db)
            .HandleAsync(new GetTagCountListQuery(), TestContext.Current.CancellationToken);

        Assert.Equal([("mixed", 1), ("public", 2)],
            tags.OrderBy(t => t.NormalizedName).Select(t => (t.NormalizedName, t.PostCount)));
    }

    [Fact]
    public async Task ListTopTagsQuery_RanksVisiblePostsBeforeLimit()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new ListTopTagsQueryHandler(_db);

        var top = await handler.HandleAsync(new ListTopTagsQuery(1), ct);
        var winner = Assert.Single(top);
        Assert.Equal("public", winner.NormalizedName);
        Assert.Equal(2, winner.PostCount);

        var all = await handler.HandleAsync(new ListTopTagsQuery(10), ct);
        Assert.Equal([("public", 2), ("mixed", 1)], all.Select(t => (t.NormalizedName, t.PostCount)));
        Assert.Empty(await handler.HandleAsync(new ListTopTagsQuery(0), ct));
    }

    [Theory]
    [InlineData("mixed", "Mixed")]
    [InlineData("public", "Public")]
    public async Task GetTagQuery_ReturnsVisibleTagByNormalizedName(string name, string displayName)
    {
        var tag = await new GetTagQueryHandler(_db)
            .HandleAsync(new GetTagQuery(name), TestContext.Current.CancellationToken);

        Assert.NotNull(tag);
        Assert.Equal(displayName, tag.DisplayName);
        Assert.Equal(name, tag.NormalizedName);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("deleted")]
    [InlineData("unused")]
    [InlineData("missing")]
    public async Task GetTagQuery_ReturnsNullForHiddenOrUnusedTag(string name)
    {
        var tag = await new GetTagQueryHandler(_db)
            .HandleAsync(new GetTagQuery(name), TestContext.Current.CancellationToken);

        Assert.Null(tag);
    }

    [Fact]
    public async Task ListTagsQuery_IncludeAllReturnsEveryTag()
    {
        var tags = await new ListTagsQueryHandler(_db)
            .HandleAsync(new ListTagsQuery(IncludeAll: true), TestContext.Current.CancellationToken);

        Assert.Equal(["deleted", "draft", "mixed", "public", "unused"], tags.Select(t => t.NormalizedName).Order());
    }

    [Fact]
    public async Task GetTagCountListQuery_IncludeAllCountsEveryPost()
    {
        var tags = await new GetTagCountListQueryHandler(_db)
            .HandleAsync(new GetTagCountListQuery(IncludeAll: true), TestContext.Current.CancellationToken);

        Assert.Equal([("deleted", 1), ("draft", 4), ("mixed", 3), ("public", 2), ("unused", 0)],
            tags.OrderBy(t => t.NormalizedName).Select(t => (t.NormalizedName, t.PostCount)));
    }

    private void AddPost(string slug, PostStatus status, bool deleted, params TagEntity[] tags)
    {
        var date = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _db.Post.Add(new PostEntity
        {
            Id = Guid.NewGuid(),
            Title = slug,
            Slug = slug,
            Author = "Author",
            PostContent = "Content",
            ContentAbstract = "Abstract",
            ContentLanguageCode = "en-us",
            ContentType = "html",
            RouteLink = $"2024/1/1/{slug}",
            CreateTimeUtc = date,
            PubDateUtc = status == PostStatus.Published ? date : null,
            PostStatus = status,
            IsDeleted = deleted,
            Tags = tags.ToList()
        });
    }
}
