using Moonglade.Data;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;

namespace Moonglade.Features.Tests.Post;

public class PostQueryTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task QuickOpen_PublishedFilterAppliesBeforeResultLimit()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var target = CreatePost(Guid.NewGuid(), "cloud-guide", PostStatus.Published, DateTime.UtcNow);
        target.LastModifiedUtc = DateTime.UtcNow.AddDays(-10);
        db.Post.AddRange(target, CreatePost(Guid.NewGuid(), "cloud-guide-old", PostStatus.Published, DateTime.UtcNow, true),
            CreatePost(Guid.NewGuid(), "cloud", PostStatus.Published, DateTime.UtcNow));
        for (var i = 0; i < 13; i++)
            db.Post.Add(CreatePost(Guid.NewGuid(), $"cloud-guide-{i}", PostStatus.Draft, null));
        await db.SaveChangesAsync(ct);

        var handler = new QuickOpenPostsQueryHandler(db);
        var links = await handler.HandleAsync(new("Cloud guide", PublishedOnly: true), ct);
        Assert.Equal(target.Id, Assert.Single(links).Id);
        var all = await handler.HandleAsync(new("Cloud guide"), ct);
        Assert.Equal(12, all.Count);
        Assert.All(all, item => Assert.Equal(PostStatus.Draft, item.Status));
    }

    [Theory]
    [InlineData("markdown", "# Hello世界 [Cloud](https://example.com) `skip me`\n\n```cs\nvar code = 123;\n```", 4)]
    [InlineData("html", "<p>It's <em>one</em>中文 &amp; two</p><pre><code>skip this</code></pre>", 5)]
    [InlineData("html", "<!-- ignore --><script>alert('test')</script><style>p {}</style><p>co<b>de</b></p><p>cats</p>", 2)]
    [InlineData("html", "<img alt='image' src='photo.jpg'>", 0)]
    public async Task DraftCounts_IncludeOnlyActiveDraftProse(string type, string content, int expected)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var draft = CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null);
        draft.ContentType = type;
        draft.PostContent = content;
        var deleted = CreatePost(Guid.NewGuid(), "old", PostStatus.Draft, null, isDeleted: true);
        db.Post.AddRange(draft, deleted, CreatePost(Guid.NewGuid(), "other", PostStatus.Draft, null));
        await db.SaveChangesAsync(ct);

        var counts = await new DraftWordCountsQueryHandler(db).HandleAsync(new([draft.Id, deleted.Id]), ct);

        Assert.Single(counts);
        Assert.Equal(expected, counts[draft.Id]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatusSegments_IncludeMetadataAndExcludeDeletedAndOtherStatuses(bool scheduled)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        const PostStatus status = PostStatus.Draft;
        var post = CreatePost(Guid.NewGuid(), "target", status, null);
        if (scheduled) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        post.PostCategory.Add(new PostCategoryEntity
        {
            Category = new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud" }
        });
        post.Tags.Add(new TagEntity { DisplayName = "Azure", NormalizedName = "azure" });
        db.Post.AddRange(post, CreatePost(Guid.NewGuid(), "deleted", status, null, isDeleted: true),
            CreatePost(Guid.NewGuid(), "published", PostStatus.Published, DateTime.UtcNow));
        await db.SaveChangesAsync(ct);

        var posts = await new ListPostSegmentByStatusQueryHandler(db)
            .HandleAsync(new ListPostSegmentByStatusQuery(PostListKind.Draft), ct);

        var result = Assert.Single(posts);
        Assert.Equal(post.Id, result.Id);
        Assert.Equal(post.ScheduledPublishTimeUtc, result.ScheduledPublishTimeUtc);
        Assert.Equal(["Cloud"], result.Categories);
        Assert.Equal(["Azure"], result.Tags);
    }

    [Fact]
    public async Task PostLists_IncludeScheduledDraftsAndSeparateDeletedPosts()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var plain = CreatePost(Guid.NewGuid(), "plain", PostStatus.Draft, null);
        var timed = CreatePost(Guid.NewGuid(), "timed", PostStatus.Draft, null);
        timed.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        var published = CreatePost(Guid.NewGuid(), "published", PostStatus.Published, DateTime.UtcNow);
        var deleted = CreatePost(Guid.NewGuid(), "deleted", PostStatus.Draft, null, isDeleted: true);
        db.Post.AddRange(plain, timed, published, deleted);
        await db.SaveChangesAsync(ct);

        var handler = new ListPostSegmentByStatusQueryHandler(db);
        async Task<Guid[]> Ids(PostListKind kind) =>
            (await handler.HandleAsync(new ListPostSegmentByStatusQuery(kind), ct)).Select(p => p.Id).Order().ToArray();

        var drafts = await handler.HandleAsync(new ListPostSegmentByStatusQuery(PostListKind.Draft), ct);
        Assert.Equal(new[] { plain.Id, timed.Id }.Order(), drafts.Select(p => p.Id).Order());
        Assert.Null(Assert.Single(drafts, p => p.Id == plain.Id).ScheduledPublishTimeUtc);
        Assert.Equal(timed.ScheduledPublishTimeUtc, Assert.Single(drafts, p => p.Id == timed.Id).ScheduledPublishTimeUtc);
        Assert.Equal([published.Id], await Ids(PostListKind.Published));
        Assert.Equal([deleted.Id], await Ids(PostListKind.Deleted));
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(0)]
    [InlineData(60)]
    public async Task NextScheduledTime_IncludesDueWorkAndIgnoresIneligiblePosts(int minutes)
    {
        using var db = CreateDbContext();
        var expected = DateTime.UtcNow.AddMinutes(minutes);
        var first = CreatePost(Guid.NewGuid(), "first", PostStatus.Draft, null);
        first.ScheduledPublishTimeUtc = expected;
        var later = CreatePost(Guid.NewGuid(), "later", PostStatus.Draft, null);
        later.ScheduledPublishTimeUtc = expected.AddHours(1);
        var deleted = CreatePost(Guid.NewGuid(), "deleted", PostStatus.Draft, null, isDeleted: true);
        deleted.ScheduledPublishTimeUtc = expected.AddHours(-1);
        var published = CreatePost(Guid.NewGuid(), "published", PostStatus.Published, expected.AddDays(-1));
        published.ScheduledPublishTimeUtc = expected.AddHours(-2);
        db.Post.AddRange(first, later, deleted, published, CreatePost(Guid.NewGuid(), "missing-time", PostStatus.Draft, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await new GetNextScheduledPostTimeQueryHandler(db).HandleAsync(new GetNextScheduledPostTimeQuery(),
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task NextScheduledTime_WithoutEligibleSchedules_ReturnsNull()
    {
        using var db = CreateDbContext();
        var deleted = CreatePost(Guid.NewGuid(), "deleted", PostStatus.Draft, null, isDeleted: true);
        deleted.ScheduledPublishTimeUtc = DateTime.UtcNow.AddMinutes(-1);
        db.Post.AddRange(deleted, CreatePost(Guid.NewGuid(), "missing-time", PostStatus.Draft, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await new GetNextScheduledPostTimeQueryHandler(db).HandleAsync(new GetNextScheduledPostTimeQuery(),
            TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task ListPostsQuery_ReturnsOnlyPublishedNotDeletedPostsOrderedByPublishDate()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "old", PostStatus.Published, DateTime.UtcNow.AddDays(-2)),
            CreatePost(Guid.NewGuid(), "new", PostStatus.Published, DateTime.UtcNow.AddDays(-1)),
            CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null),
            CreatePost(Guid.NewGuid(), "deleted", PostStatus.Published, DateTime.UtcNow, isDeleted: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPostsQueryHandler(db);

        var result = await handler.HandleAsync(new ListPostsQuery(10, 1), TestContext.Current.CancellationToken);

        Assert.Collection(result,
            p => Assert.Equal("new", p.Slug),
            p => Assert.Equal("old", p.Slug));
    }

    [Fact]
    public async Task ListPostsQuery_FiltersByCategory()
    {
        using var db = CreateDbContext();
        var targetCategoryId = 100;
        var otherCategoryId = 101;
        var targetPost = CreatePost(Guid.NewGuid(), "target", PostStatus.Published, DateTime.UtcNow.AddDays(-1));
        targetPost.PostCategory.Add(new PostCategoryEntity { PostId = targetPost.Id, CategoryId = targetCategoryId });
        var otherPost = CreatePost(Guid.NewGuid(), "other", PostStatus.Published, DateTime.UtcNow);
        otherPost.PostCategory.Add(new PostCategoryEntity { PostId = otherPost.Id, CategoryId = otherCategoryId });
        db.Post.AddRange(targetPost, otherPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPostsQueryHandler(db);

        var result = await handler.HandleAsync(new ListPostsQuery(10, 1, targetCategoryId), TestContext.Current.CancellationToken);

        Assert.Single(result);
        Assert.Equal("target", result[0].Slug);
    }

    [Fact]
    public async Task CategoryCountAndList_IntegerFilter_ExcludeOtherCategoriesDraftsAndDeletedPosts()
    {
        using var db = CreateDbContext();
        var published = CreatePost(Guid.NewGuid(), "published", PostStatus.Published, DateTime.UtcNow);
        var draft = CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null);
        var deleted = CreatePost(Guid.NewGuid(), "deleted", PostStatus.Published, DateTime.UtcNow, isDeleted: true);
        var other = CreatePost(Guid.NewGuid(), "other", PostStatus.Published, DateTime.UtcNow);
        foreach (var post in new[] { published, draft, deleted })
            post.PostCategory.Add(new PostCategoryEntity { PostId = post.Id, CategoryId = 100 });
        other.PostCategory.Add(new PostCategoryEntity { PostId = other.Id, CategoryId = 101 });
        db.Post.AddRange(published, draft, deleted, other);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var count = new CountPostQueryHandler(db);
        var list = new ListPostsQueryHandler(db);
        Assert.Equal(1, await count.HandleAsync(new CountPostQuery(CountType.Category, 100), TestContext.Current.CancellationToken));
        Assert.Equal(0, await count.HandleAsync(new CountPostQuery(CountType.Category, 999), TestContext.Current.CancellationToken));
        Assert.Equal(2, await count.HandleAsync(new CountPostQuery(CountType.Public), TestContext.Current.CancellationToken));
        Assert.Equal("published", Assert.Single(await list.HandleAsync(new ListPostsQuery(10, 1, 100), TestContext.Current.CancellationToken)).Slug);
        Assert.Empty(await list.HandleAsync(new ListPostsQuery(10, 1, 999), TestContext.Current.CancellationToken));
        Assert.Equal(2, (await list.HandleAsync(new ListPostsQuery(10, 1), TestContext.Current.CancellationToken)).Count);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            count.HandleAsync(new CountPostQuery(CountType.Category), TestContext.Current.CancellationToken));
        Assert.Equal("CatId must be provided for Category count.", exception.Message);
    }

    [Fact]
    public async Task SearchPostQuery_EmptyKeyword_ThrowsArgumentException()
    {
        using var db = CreateDbContext();
        var handler = new SearchPostQueryHandler(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.HandleAsync(new SearchPostQuery("   "), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SearchPostQuery_SearchesAllFieldsCaseInsensitively()
    {
        using var db = CreateDbContext();
        var titlePost = CreatePost(Guid.NewGuid(), "title-match", PostStatus.Published, DateTime.UtcNow.AddDays(-1), title: "Azure Functions Guide");
        var tagPost = CreatePost(Guid.NewGuid(), "tag-match", PostStatus.Published, DateTime.UtcNow.AddDays(-2), title: "Serverless Notes");
        tagPost.Tags.Add(new TagEntity { DisplayName = "Azure", NormalizedName = "azure" });
        var abstractPost = CreatePost(Guid.NewGuid(), "abstract-match", PostStatus.Published, DateTime.UtcNow.AddDays(-3), title: "Serverless Notes", contentAbstract: "Azure hosting");
        var keywordPost = CreatePost(Guid.NewGuid(), "keyword-match", PostStatus.Published, DateTime.UtcNow.AddDays(-4), title: "Serverless Notes");
        keywordPost.Keywords = "Azure";
        var category = new CategoryEntity { Id = 100, Slug = "cloud", DisplayName = "Azure" };
        var categoryPost = CreatePost(Guid.NewGuid(), "category-match", PostStatus.Published, DateTime.UtcNow.AddDays(-5), title: "Serverless Notes");
        categoryPost.PostCategory.Add(new PostCategoryEntity { Post = categoryPost, Category = category, CategoryId = category.Id });
        db.Category.Add(category);
        db.Post.AddRange(titlePost, tagPost, abstractPost, keywordPost, categoryPost,
            CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null, title: "Azure Draft"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new SearchPostQueryHandler(db);

        var result = await handler.HandleAsync(new SearchPostQuery("aZuRe"), TestContext.Current.CancellationToken);

        Assert.Equal(5, result.TotalRows);
        Assert.Contains(result.Posts, p => p.Slug == "title-match");
        Assert.Contains(result.Posts, p => p.Slug == "tag-match");
        Assert.Contains(result.Posts, p => p.Slug == "abstract-match");
        Assert.Contains(result.Posts, p => p.Slug == "keyword-match");
        Assert.Contains(result.Posts, p => p.Slug == "category-match");
        Assert.DoesNotContain(result.Posts, p => p.Slug == "draft");
    }

    [Fact]
    public async Task SearchPostQuery_MultipleWordsRequiresAllWordsInTitle()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "match", PostStatus.Published, DateTime.UtcNow, title: "Azure Functions Guide"),
            CreatePost(Guid.NewGuid(), "partial", PostStatus.Published, DateTime.UtcNow.AddDays(-1), title: "Azure Guide"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new SearchPostQueryHandler(db);

        var result = await handler.HandleAsync(new SearchPostQuery("Azure Functions"), TestContext.Current.CancellationToken);

        Assert.Single(result.Posts);
        Assert.Equal("match", result.Posts[0].Slug);
    }

    [Fact]
    public async Task SearchPostQuery_PaginatesAndSorts()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "b", PostStatus.Published, DateTime.UtcNow.AddDays(-1), title: "Azure B"),
            CreatePost(Guid.NewGuid(), "a", PostStatus.Published, DateTime.UtcNow.AddDays(-2), title: "Azure A"),
            CreatePost(Guid.NewGuid(), "c", PostStatus.Published, DateTime.UtcNow, title: "Azure C"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new SearchPostQueryHandler(db);

        var result = await handler.HandleAsync(
            new SearchPostQuery("Azure", PageSize: 2, PageIndex: 1, Sort: SearchPostSort.TitleAscending),
            TestContext.Current.CancellationToken);

        Assert.Equal(3, result.TotalRows);
        Assert.Collection(result.Posts,
            p => Assert.Equal("a", p.Slug),
            p => Assert.Equal("b", p.Slug));
    }

    [Theory]
    [InlineData(SearchPostSort.Newest)]
    [InlineData(SearchPostSort.Oldest)]
    [InlineData(SearchPostSort.TitleAscending)]
    [InlineData(SearchPostSort.TitleDescending)]
    public async Task SearchPostQuery_OrdersTiedPostsByIdAcrossPages(SearchPostSort sort)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        await SeedPostsWithTiedSortFieldsAsync(db, ct);
        var handler = new SearchPostQueryHandler(db);
        var query = new SearchPostQuery("Azure", PageSize: 1, Sort: sort);

        var first = await handler.HandleAsync(query, ct);
        var second = await handler.HandleAsync(query with { PageIndex = 2 }, ct);

        Assert.Equal("first", Assert.Single(first.Posts).Slug);
        Assert.Equal("second", Assert.Single(second.Posts).Slug);
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(2_000, 10)]
    [InlineData(2_000, int.MaxValue)]
    public async Task SearchPostQuery_PageBeyondTheResults_ReturnsEmptyPageAndFilteredTotal(int pageIndex, int pageSize)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "azure", PostStatus.Published, DateTime.UtcNow),
            CreatePost(Guid.NewGuid(), "unrelated", PostStatus.Published, DateTime.UtcNow));
        await db.SaveChangesAsync(ct);

        var result = await new SearchPostQueryHandler(db)
            .HandleAsync(new SearchPostQuery("Azure", PageSize: pageSize, PageIndex: pageIndex), ct);

        Assert.Empty(result.Posts);
        Assert.Equal(1, result.TotalRows);
    }

    [Fact]
    public async Task SearchPostQuery_PageAboveLimit_RejectsPageIndex()
    {
        using var db = CreateDbContext();
        var handler = new SearchPostQueryHandler(db);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            handler.HandleAsync(new SearchPostQuery("Azure", PageIndex: 2_001), TestContext.Current.CancellationToken));

        Assert.Equal(nameof(SearchPostQuery.PageIndex), exception.ParamName);
    }

    [Fact]
    public async Task SearchPostQuery_FiltersByCategoryTagLanguageAndDate()
    {
        using var db = CreateDbContext();
        var category = new CategoryEntity { Id = 100, Slug = "cloud", DisplayName = "Cloud" };
        var tag = new TagEntity { DisplayName = "Azure", NormalizedName = "azure" };
        var matchingPost = CreatePost(
            Guid.NewGuid(),
            "match",
            PostStatus.Published,
            new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc),
            title: "Azure Guide",
            languageCode: "en-us");
        matchingPost.Tags.Add(tag);
        matchingPost.PostCategory.Add(new PostCategoryEntity
        {
            Post = matchingPost,
            PostId = matchingPost.Id,
            Category = category,
            CategoryId = category.Id
        });
        db.Category.Add(category);
        db.Post.AddRange(
            matchingPost,
            CreatePost(Guid.NewGuid(), "wrong-language", PostStatus.Published, new DateTime(2024, 4, 10, 0, 0, 0, DateTimeKind.Utc), title: "Azure Guide", languageCode: "de-de"),
            CreatePost(Guid.NewGuid(), "wrong-date", PostStatus.Published, new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc), title: "Azure Guide"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new SearchPostQueryHandler(db);

        var result = await handler.HandleAsync(
            new SearchPostQuery(
                "Azure",
                CategorySlug: "cloud",
                Tag: "azure",
                LanguageCode: "en-us",
                StartDateUtc: new DateTime(2024, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDateUtc: new DateTime(2024, 4, 30, 0, 0, 0, DateTimeKind.Utc)),
            TestContext.Current.CancellationToken);

        Assert.Single(result.Posts);
        Assert.Equal("match", result.Posts[0].Slug);
    }

    [Fact]
    public async Task ListPostSegmentQuery_FiltersByTitleAbstractAndTag()
    {
        using var db = CreateDbContext();
        var matchingPost = CreatePost(Guid.NewGuid(), "match", PostStatus.Published, DateTime.UtcNow, title: "Azure Functions Guide", contentAbstract: "Serverless hosting notes");
        matchingPost.Tags.Add(new TagEntity { DisplayName = "Cloud", NormalizedName = "cloud" });
        var wrongTitlePost = CreatePost(Guid.NewGuid(), "wrong-title", PostStatus.Published, DateTime.UtcNow.AddDays(-1), title: "ASP.NET Core Guide", contentAbstract: "Serverless hosting notes");
        wrongTitlePost.Tags.Add(new TagEntity { DisplayName = "Cloud", NormalizedName = "cloud" });
        var wrongAbstractPost = CreatePost(Guid.NewGuid(), "wrong-abstract", PostStatus.Published, DateTime.UtcNow.AddDays(-2), title: "Azure Functions Guide", contentAbstract: "Container hosting notes");
        wrongAbstractPost.Tags.Add(new TagEntity { DisplayName = "Cloud", NormalizedName = "cloud" });
        var wrongTagPost = CreatePost(Guid.NewGuid(), "wrong-tag", PostStatus.Published, DateTime.UtcNow.AddDays(-3), title: "Azure Functions Guide", contentAbstract: "Serverless hosting notes");
        wrongTagPost.Tags.Add(new TagEntity { DisplayName = "DevOps", NormalizedName = "devops" });
        db.Post.AddRange(matchingPost, wrongTitlePost, wrongAbstractPost, wrongTagPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPostSegmentQueryHandler(db);

        var (posts, totalRows) = await handler.HandleAsync(
            new ListPostSegmentQuery(PostStatus.Published, 0, 10, new PostFilter("Azure", "Serverless", "Cloud")),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, totalRows);
        Assert.Single(posts);
        Assert.Equal("match", posts[0].Slug);
    }

    [Fact]
    public async Task ListPostSegmentQuery_OrdersByPublishDateAscendingWhenRequested()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "new", PostStatus.Published, DateTime.UtcNow),
            CreatePost(Guid.NewGuid(), "old", PostStatus.Published, DateTime.UtcNow.AddDays(-2)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPostSegmentQueryHandler(db);

        var (posts, _) = await handler.HandleAsync(
            new ListPostSegmentQuery(PostStatus.Published, 0, 10, new PostFilter(SortDescending: false)),
            TestContext.Current.CancellationToken);

        Assert.Collection(posts,
            p => Assert.Equal("old", p.Slug),
            p => Assert.Equal("new", p.Slug));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListPostSegmentQuery_OrdersTiedPostsByIdAcrossPages(bool sortDescending)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        await SeedPostsWithTiedSortFieldsAsync(db, ct);
        var handler = new ListPostSegmentQueryHandler(db);
        var filter = new PostFilter(SortDescending: sortDescending);

        var (first, _) = await handler.HandleAsync(new ListPostSegmentQuery(PostStatus.Published, 0, 1, filter), ct);
        var (second, _) = await handler.HandleAsync(new ListPostSegmentQuery(PostStatus.Published, 1, 1, filter), ct);

        Assert.Equal("first", Assert.Single(first).Slug);
        Assert.Equal("second", Assert.Single(second).Slug);
    }

    [Fact]
    public async Task GetPostBySlugQuery_ReturnsOnlyPublishedNotDeletedPost()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "published", PostStatus.Published, DateTime.UtcNow, routeLink: "2024/1/1/published"),
            CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null, routeLink: "2024/1/1/draft"),
            CreatePost(Guid.NewGuid(), "deleted", PostStatus.Published, DateTime.UtcNow, isDeleted: true, routeLink: "2024/1/1/deleted"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetPostBySlugQueryHandler(db);

        var found = await handler.HandleAsync(new GetPostBySlugQuery("2024/1/1/published"), TestContext.Current.CancellationToken);
        var draft = await handler.HandleAsync(new GetPostBySlugQuery("2024/1/1/draft"), TestContext.Current.CancellationToken);
        var deleted = await handler.HandleAsync(new GetPostBySlugQuery("2024/1/1/deleted"), TestContext.Current.CancellationToken);

        Assert.NotNull(found);
        Assert.Equal("published", found.Slug);
        Assert.Null(draft);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task ListFeaturedQuery_ReturnsOnlyFeaturedPublishedPosts()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "featured", PostStatus.Published, DateTime.UtcNow, isFeatured: true),
            CreatePost(Guid.NewGuid(), "not-featured", PostStatus.Published, DateTime.UtcNow.AddDays(-1)),
            CreatePost(Guid.NewGuid(), "draft-featured", PostStatus.Draft, null, isFeatured: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListFeaturedQueryHandler(db);

        var result = await handler.HandleAsync(new ListFeaturedQuery(10, 1), TestContext.Current.CancellationToken);

        Assert.Single(result);
        Assert.Equal("featured", result[0].Slug);
    }

    [Fact]
    public async Task ListByTagQuery_ReturnsPublishedPostsForTag()
    {
        using var db = CreateDbContext();
        var tag = new TagEntity { DisplayName = "Azure", NormalizedName = "azure" };
        var taggedPost = CreatePost(Guid.NewGuid(), "tagged", PostStatus.Published, DateTime.UtcNow);
        taggedPost.Tags.Add(tag);
        var draftTaggedPost = CreatePost(Guid.NewGuid(), "draft-tagged", PostStatus.Draft, null);
        draftTaggedPost.Tags.Add(tag);
        db.Post.AddRange(taggedPost, draftTaggedPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListByTagQueryHandler(db);

        var result = await handler.HandleAsync(new ListByTagQuery(tag.Id, 10, 1), TestContext.Current.CancellationToken);

        Assert.Single(result);
        Assert.Equal("tagged", result[0].Slug);
    }

    [Fact]
    public async Task GetArchiveQuery_GroupsPublishedPostsByYearAndMonth()
    {
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePost(Guid.NewGuid(), "jan-1", PostStatus.Published, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(Guid.NewGuid(), "jan-2", PostStatus.Published, new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(Guid.NewGuid(), "feb", PostStatus.Published, new DateTime(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
            CreatePost(Guid.NewGuid(), "draft", PostStatus.Draft, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new GetArchiveQueryHandler(db);

        var result = await handler.HandleAsync(new GetArchiveQuery(), TestContext.Current.CancellationToken);

        Assert.Contains(result, a => a.Year == 2024 && a.Month == 1 && a.Count == 2);
        Assert.Contains(result, a => a.Year == 2024 && a.Month == 2 && a.Count == 1);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task PublishedList_CombinesMetadataAndHalfOpenLocalDayBeforeCounting()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(8));
        var category = new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud" };
        var tag = new TagEntity { DisplayName = "Azure", NormalizedName = "azure" };
        foreach (var slug in new[] { "match", "early", "late", "other", "outdated", "ordinary" })
        {
            var date = slug switch
            {
                "early" => start.AddTicks(-1),
                "late" => start.AddDays(1),
                _ => start
            };
            var post = CreatePost(Guid.NewGuid(), slug, PostStatus.Published, date.UtcDateTime, isFeatured: slug != "ordinary");
            post.IsOutdated = slug == "outdated";
            if (slug != "other") post.PostCategory.Add(new PostCategoryEntity { Category = category });
            post.Tags.Add(tag);
            db.Post.Add(post);
        }
        await db.SaveChangesAsync(ct);

        var filter = new PostFilter(CategoryId: 100, Featured: true, Outdated: false,
            PublishedFrom: start, PublishedBefore: start.AddDays(1));
        var result = await new ListPostSegmentQueryHandler(db).HandleAsync(
            new ListPostSegmentQuery(PostStatus.Published, 0, 1, filter), ct);

        Assert.Equal(1, result.TotalRows);
        var match = Assert.Single(result.Posts);
        Assert.Equal("match", match.Slug);
        Assert.Equal("Cloud", Assert.Single(match.Categories));
        Assert.Equal("Azure", Assert.Single(match.Tags));
    }

    private static async Task SeedPostsWithTiedSortFieldsAsync(BlogDbContext db, CancellationToken ct)
    {
        var published = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Post.AddRange(
            CreatePost(Guid.Parse("00000000-0000-0000-0000-000000000002"), "second", PostStatus.Published, published, title: "Azure"),
            CreatePost(Guid.Parse("00000000-0000-0000-0000-000000000001"), "first", PostStatus.Published, published, title: "Azure"));
        await db.SaveChangesAsync(ct);
    }

    private static PostEntity CreatePost(
        Guid id,
        string slug,
        PostStatus status,
        DateTime? pubDateUtc,
        bool isDeleted = false,
        bool isFeatured = false,
        string? title = null,
        string? routeLink = null,
        string? contentAbstract = null,
        string languageCode = "en-us")
    {
        return new PostEntity
        {
            Id = id,
            Title = title ?? slug,
            Slug = slug,
            Author = "Author",
            PostContent = "Content",
            CommentEnabled = true,
            CreateTimeUtc = DateTime.UtcNow.AddDays(-3),
            LastModifiedUtc = DateTime.UtcNow.AddDays(-2),
            ContentAbstract = contentAbstract ?? "Abstract",
            ContentLanguageCode = languageCode,
            IsFeedIncluded = true,
            PubDateUtc = pubDateUtc,
            PostStatus = status,
            IsDeleted = isDeleted,
            IsFeatured = isFeatured,
            RouteLink = routeLink ?? (pubDateUtc.HasValue ? $"{pubDateUtc:yyyy/M/d}/{slug}" : null),
            ContentType = "html"
        };
    }
}
