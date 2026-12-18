using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moq;

namespace Moonglade.Features.Tests.Post;

public class UpdatePostCommandTests
{
    [Theory]
    [InlineData(PostStatus.Draft)]
    [InlineData(PostStatus.Published)]
    public async Task Save_RejectsStaleOrMissingVersionBeforeChangingContent(PostStatus status)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), status, "original");
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = CreateHandler(db);
        var model = CreatePostEditModel(status);
        var command = new UpdatePostCommand(post.Id, model);
        await Assert.ThrowsAsync<PostChangedException>(() => handler.HandleAsync(command, ct));
        command = command with { ExpectedModifiedUtc = post.LastModifiedUtc };
        await handler.HandleAsync(command, ct);
        model.Title = "Late edit";
        await Assert.ThrowsAsync<PostChangedException>(() => handler.HandleAsync(command, ct));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal("Test Post", post.Title);
    }

    [Fact]
    public async Task UnpublishedDraft_CanReleaseItsRouteAndRepublishWithNewSlug()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "original", DateTime.UtcNow);
        post.RouteLink = $"{post.PubDateUtc:yyyy/M/d}/original";
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var model = CreatePostEditModel(PostStatus.Draft);
        model.Slug = "";
        var handler = CreateHandler(db);
        var command = new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc };
        await handler.HandleAsync(command, ct);
        command = command with { ExpectedModifiedUtc = post.LastModifiedUtc };
        Assert.Null(post.RouteLink);
        Assert.Empty(post.Slug);
        model.Action = PostSaveAction.Publish;
        await Assert.ThrowsAsync<InvalidPostContentException>(() => handler.HandleAsync(command, ct));
        model.Slug = "new-address";
        await handler.HandleAsync(command, ct);
        Assert.Equal($"{post.PubDateUtc:yyyy/M/d}/new-address", post.RouteLink);
    }

    [Theory]
    [InlineData(PostStatus.Draft)]
    [InlineData(PostStatus.Published)]
    public async Task ScheduledOrPublishedSave_RequiresAbstract(PostStatus status)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), status, "original");
        if (status == PostStatus.Draft) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var model = CreatePostEditModel(status);
        model.Abstract = " ";
        var command = new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc };
        await Assert.ThrowsAsync<InvalidPostContentException>(() => CreateHandler(db).HandleAsync(command, ct));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_ScheduleWithoutSummary_PreservesDraft(bool alreadyScheduled)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "original");
        var target = DateTime.UtcNow.AddDays(2);
        DateTime? original = alreadyScheduled ? target.AddDays(-1) : null;
        post.ScheduledPublishTimeUtc = original;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = target;
        model.Abstract = " ";
        var command = new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc };

        var error = await Assert.ThrowsAsync<InvalidPostContentException>(() => CreateHandler(db).HandleAsync(command, ct));

        Assert.False(error.IsDraft);
        Assert.False(db.ChangeTracker.HasChanges());
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Equal(original, saved.ScheduledPublishTimeUtc);
        Assert.Equal("original", saved.Slug);
        Assert.Equal(command.ExpectedModifiedUtc, saved.LastModifiedUtc);
    }

    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Theory]
    [InlineData(PostStatus.Draft, "markdown", "html")]
    [InlineData(PostStatus.Published, "html", "markdown")]
    [InlineData(PostStatus.Draft, "", "markdown")]
    public async Task HandleAsync_RejectsFormatChangesBeforeApplyingEdits(PostStatus status, string stored, string requested)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), status, "original", status == PostStatus.Published ? DateTime.UtcNow : null);
        post.ContentType = stored;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var model = CreatePostEditModel(status);
        model.ContentType = requested;
        model.Action = status == PostStatus.Draft ? PostSaveAction.Publish : PostSaveAction.Save;
        await Assert.ThrowsAsync<PostChangedException>(() =>
            CreateHandler(db).HandleAsync(new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct));

        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(stored, post.ContentType);
        Assert.Equal(status, post.PostStatus);
        Assert.Equal("Content", post.PostContent);
    }

    [Fact]
    public async Task HandleAsync_LegacyHtmlKeepsItsOriginalFormatMarker()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "legacy");
        post.ContentType = "";
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var model = CreatePostEditModel(PostStatus.Draft);
        await CreateHandler(db).HandleAsync(new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct);

        Assert.Equal("", post.ContentType);
        Assert.Equal(model.EditorContent, post.PostContent);
    }

    [Fact]
    public async Task HandleAsync_ExistingPublishedPost_DoesNotResetPublishDate()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var originalPubDate = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var existingPost = CreatePostEntity(postId, PostStatus.Published, "old-slug", originalPubDate);
        db.Post.Add(existingPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var events = new Mock<IEventMediator>();
        var handler = new UpdatePostCommandHandler(db, Mock.Of<ILogger<UpdatePostCommandHandler>>(), events.Object);
        var model = CreatePostEditModel(PostStatus.Published);
        model.Slug = "new-slug";
        var previous = existingPost.LastModifiedUtc;

        var result = await handler.HandleAsync(new UpdatePostCommand(postId, model) { ExpectedModifiedUtc = existingPost.LastModifiedUtc }, TestContext.Current.CancellationToken);

        Assert.False(result.IsFirstPublication);
        Assert.Equal(previous, result.PreviousModifiedUtc);
        Assert.IsType<PostChangedEvent>(Assert.Single(events.Invocations).Arguments[0]);
        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(post.LastModifiedUtc, result.LastModifiedUtc);
        Assert.Equal(0, Assert.IsType<DateTime>(result.LastModifiedUtc).Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(originalPubDate, post.PubDateUtc);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(originalPubDate, result.PubDateUtc);
        Assert.Equal("2024/1/2/new-slug", post.RouteLink);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task HandleAsync_UnpublishedToPublished_SetsPublishDateAndClearsSchedule(bool scheduled, bool returning)
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var original = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var existingPost = CreatePostEntity(postId, PostStatus.Draft, "unpublished-post", returning ? original : null);
        existingPost.ScheduledPublishTimeUtc = scheduled ? DateTime.UtcNow.AddDays(1) : null;
        db.Post.Add(existingPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var events = new Mock<IEventMediator>();
        var handler = new UpdatePostCommandHandler(db, Mock.Of<ILogger<UpdatePostCommandHandler>>(), events.Object);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Publish;
        var previous = existingPost.LastModifiedUtc;
        var before = DateTime.UtcNow;

        var result = await handler.HandleAsync(new UpdatePostCommand(postId, model)
        {
            ExpectedModifiedUtc = existingPost.LastModifiedUtc
        }, TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        Assert.Equal(!returning, result.IsFirstPublication);
        Assert.Equal(previous, result.PreviousModifiedUtc);
        Assert.IsType<PostChangedEvent>(Assert.Single(events.Invocations).Arguments[0]);
        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.NotNull(post.PubDateUtc);
        if (returning) Assert.Equal(original, post.PubDateUtc.Value);
        else Assert.InRange(post.PubDateUtc.Value, before, after);
        Assert.NotNull(result.RouteLink);
        Assert.Contains("test-post", result.RouteLink);
        Assert.Equal(result.RouteLink, post.RouteLink);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Theory]
    [InlineData(PostSaveAction.Schedule)]
    [InlineData(PostSaveAction.Publish)]
    public async Task HandleAsync_PublishedPost_RejectsDraftOnlyActions(PostSaveAction action)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var date = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "original", date);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var model = CreatePostEditModel(PostStatus.Published);
        model.Action = action;
        model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        await Assert.ThrowsAsync<PostChangedException>(() => CreateHandler(db).HandleAsync(
            new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct));
        await db.Entry(post).ReloadAsync(ct);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(date, post.PubDateUtc);
        Assert.Equal("2024/1/2/original", post.RouteLink);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task HandleAsync_SaveScheduledDraft_PreservesScheduleAndRejectsPastReschedule()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "original");
        var due = DateTime.UtcNow.AddDays(1);
        post.ScheduledPublishTimeUtc = due;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = CreateHandler(db);
        var model = CreatePostEditModel(PostStatus.Draft);
        await handler.HandleAsync(new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct);
        await db.Entry(post).ReloadAsync(ct);
        Assert.Equal("test-post", post.Slug);
        Assert.Equal(due, post.ScheduledPublishTimeUtc);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(-1);
        await Assert.ThrowsAsync<InvalidScheduleTimeException>(() => handler.HandleAsync(
            new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct));
        await db.Entry(post).ReloadAsync(ct);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Equal(due, post.ScheduledPublishTimeUtc);
    }

    [Theory]
    [InlineData(PostStatus.Published, PostStatus.Draft)]
    [InlineData(PostStatus.Draft, PostStatus.Published)]
    public async Task HandleAsync_StatusMismatch_RejectsOrdinarySave(PostStatus previousStatus, PostStatus requested)
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var existingPost = CreatePostEntity(postId, previousStatus, "test-post",
            previousStatus == PostStatus.Published ? DateTime.UtcNow.AddDays(-1) : null);
        var originalDate = existingPost.PubDateUtc;
        var originalRoute = existingPost.RouteLink;
        db.Post.Add(existingPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = CreateHandler(db);

        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<PostChangedException>(() => handler.HandleAsync(new UpdatePostCommand(postId, CreatePostEditModel(requested))
        {
            ExpectedModifiedUtc = existingPost.LastModifiedUtc
        }, ct));
        await db.Entry(existingPost).ReloadAsync(ct);
        Assert.Equal(previousStatus, existingPost.PostStatus);
        Assert.Equal(originalDate, existingPost.PubDateUtc);
        Assert.Equal(originalRoute, existingPost.RouteLink);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_ToScheduled_SetsDraftSchedule(bool alreadyScheduled)
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var existingPost = CreatePostEntity(postId, PostStatus.Draft, "test-post");
        existingPost.ScheduledPublishTimeUtc = alreadyScheduled ? DateTime.UtcNow.AddHours(1) : null;
        db.Post.Add(existingPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var scheduledTime = DateTime.UtcNow.AddDays(1);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = scheduledTime;
        var handler = CreateHandler(db);

        var result = await handler.HandleAsync(new UpdatePostCommand(postId, model)
        {
            ExpectedModifiedUtc = existingPost.LastModifiedUtc
        }, TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Null(post.PubDateUtc);
        Assert.Equal(scheduledTime, post.ScheduledPublishTimeUtc);
        Assert.Null(post.RouteLink);
        Assert.Null(result.RouteLink);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_StaleScheduleChange_RejectsUpdate(bool alreadyScheduled)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "original");
        var model = CreatePostEditModel(PostStatus.Draft);
        if (alreadyScheduled) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        else
        {
            model.Action = PostSaveAction.Schedule;
            model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(2);
        }
        var originalSchedule = post.ScheduledPublishTimeUtc;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var command = new UpdatePostCommand(post.Id, model)
        {
            ExpectedModifiedUtc = post.LastModifiedUtc?.AddMinutes(-1)
        };
        await Assert.ThrowsAsync<PostChangedException>(() => CreateHandler(db).HandleAsync(command, ct));

        await db.Entry(post).ReloadAsync(ct);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Equal(originalSchedule, post.ScheduledPublishTimeUtc);
        Assert.Equal("original", post.Slug);
    }

    [Fact]
    public async Task HandleAsync_NormalizedTagMatch_PreservesExistingLinksToLegacyRows()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "draft");
        post.Tags.Add(new TagEntity { Id = 1, DisplayName = "Azure", NormalizedName = "azure" });
        post.Tags.Add(new TagEntity { Id = 2, DisplayName = "AZURE", NormalizedName = "azure" });
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Tags = "azure";

        await CreateHandler(db).HandleAsync(new UpdatePostCommand(post.Id, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct);

        var saved = await db.Post.AsNoTracking().Include(p => p.Tags).SingleAsync(ct);
        Assert.Equal([1, 2], saved.Tags.Select(t => t.Id).Order());
    }

    [Fact]
    public async Task HandleAsync_ReplacesCategoriesAndTags()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var oldCategoryId = 100;
        var newCategoryId = 101;
        var oldTag = new TagEntity { DisplayName = "old", NormalizedName = "old" };
        var post = CreatePostEntity(postId, PostStatus.Draft, "draft-post");
        post.PostCategory.Add(new PostCategoryEntity { PostId = postId, CategoryId = oldCategoryId });
        post.Tags.Add(oldTag);

        db.Category.AddRange(
            new CategoryEntity { Id = oldCategoryId, Slug = "old", DisplayName = "Old", Note = "Old" },
            new CategoryEntity { Id = newCategoryId, Slug = "new", DisplayName = "New", Note = "New" });
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var model = CreatePostEditModel(PostStatus.Draft);
        model.SelectedCatIds = [newCategoryId];
        model.Tags = "new-tag";
        var handler = CreateHandler(db);

        await handler.HandleAsync(new UpdatePostCommand(postId, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, TestContext.Current.CancellationToken);

        var updatedPost = await db.Post
            .Include(p => p.PostCategory)
            .Include(p => p.Tags)
            .SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Collection(updatedPost.PostCategory, pc => Assert.Equal(newCategoryId, pc.CategoryId));
        Assert.Equal(postId, updatedPost.Id);
        Assert.All(updatedPost.PostCategory, pc => Assert.Equal(postId, pc.PostId));
        Assert.DoesNotContain(updatedPost.Tags, t => t.DisplayName == "old");
        Assert.Contains(updatedPost.Tags, t => t.DisplayName == "new-tag");
    }

    [Fact]
    public async Task HandleAsync_EmptyCategorySelection_RemovesPersistedLinksWithoutChangingPostGuid()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Draft, "draft-post");
        db.Category.AddRange(
            new CategoryEntity { Id = 100, Slug = "first", DisplayName = "First", Note = "First" },
            new CategoryEntity { Id = 101, Slug = "second", DisplayName = "Second", Note = "Second" });
        post.PostCategory.Add(new PostCategoryEntity { PostId = postId, CategoryId = 100 });
        post.PostCategory.Add(new PostCategoryEntity { PostId = postId, CategoryId = 101 });
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var model = CreatePostEditModel(PostStatus.Draft);
        model.SelectedCatIds = [];
        await CreateHandler(db).HandleAsync(new UpdatePostCommand(postId, model) { ExpectedModifiedUtc = post.LastModifiedUtc }, TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var reloaded = await db.Post.Include(p => p.PostCategory)
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(postId, reloaded.Id);
        Assert.Empty(reloaded.PostCategory);
        Assert.Empty(await db.PostCategory.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, await db.Category.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_WithAiAssistedContent_UpdatesDisclosure()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var original = CreatePostEntity(postId, PostStatus.Draft, "draft-post");
        db.Post.Add(original);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var model = CreatePostEditModel(PostStatus.Draft);
        model.ContainsAiAssistedContent = true;
        var handler = CreateHandler(db);

        await handler.HandleAsync(new UpdatePostCommand(postId, model) { ExpectedModifiedUtc = original.LastModifiedUtc }, TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.True(post.ContainsAiAssistedContent);
    }

    [Fact]
    public async Task HandleAsync_PostDoesNotExist_ReportsConflict()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var postId = Guid.NewGuid();

        var exception = await Assert.ThrowsAsync<PostChangedException>(() =>
            handler.HandleAsync(new UpdatePostCommand(postId, CreatePostEditModel(PostStatus.Draft)), TestContext.Current.CancellationToken));

        Assert.Contains(postId.ToString(), exception.Message);
    }

    [Theory]
    [InlineData((PostStatus)0)]
    [InlineData((PostStatus)2)]
    [InlineData((PostStatus)4)]
    [InlineData((PostStatus)99)]
    public async Task HandleAsync_InvalidWriteStatus_DoesNotPersistChanges(PostStatus status)
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var pubDateUtc = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var post = CreatePostEntity(postId, PostStatus.Published, "published-post", pubDateUtc);
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var handler = CreateHandler(db);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            handler.HandleAsync(new UpdatePostCommand(postId, CreatePostEditModel(status)) { ExpectedModifiedUtc = post.LastModifiedUtc }, TestContext.Current.CancellationToken));

        await db.Entry(post).ReloadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(pubDateUtc, post.PubDateUtc);
        Assert.Equal("published-post", post.Slug);
    }

    [Fact]
    public async Task HandleAsync_DraftPublicRouteCollision_SuffixesPublishedDraft()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        // The handler reads UtcNow directly. Cover a midnight rollover during the save.
        var today = DateTime.UtcNow.Date;
        var original = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "test-post", today);
        var tomorrow = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "test-post", today.AddDays(1));
        var draft = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "draft");
        db.Post.AddRange(original, tomorrow, draft);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Publish;
        model.Slug = "test-post";
        var result = await CreateHandler(db).HandleAsync(new UpdatePostCommand(draft.Id, model) { ExpectedModifiedUtc = draft.LastModifiedUtc }, ct);

        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var published = saved[draft.Id];
        Assert.False(published.IsDeleted);
        Assert.Equal(PostStatus.Published, published.PostStatus);
        Assert.NotNull(published.PubDateUtc);
        var day = published.PubDateUtc.Value.Date;
        Assert.InRange(day, today, today.AddDays(1));
        var owner = saved[day == today ? original.Id : tomorrow.Id];
        Assert.False(owner.IsDeleted);
        Assert.Equal(PostStatus.Published, owner.PostStatus);
        Assert.Equal("test-post", owner.Slug);
        Assert.Equal($"{day:yyyy/M/d}/test-post", owner.RouteLink);
        Assert.Matches(@"^test-post-[^/\s]+$", published.Slug);
        Assert.Equal($"{day:yyyy/M/d}/{published.Slug}", published.RouteLink);
        Assert.Equal(published.RouteLink, result.RouteLink);
    }

    private static UpdatePostCommandHandler CreateHandler(BlogDbContext db)
    {
        var logger = new Mock<ILogger<UpdatePostCommandHandler>>();
        return new UpdatePostCommandHandler(db, logger.Object, Mock.Of<IEventMediator>());
    }

    private static PostEditModel CreatePostEditModel(PostStatus postStatus)
    {
        return new PostEditModel
        {
            Title = "Test Post",
            Slug = "test-post",
            Author = "Author",
            SelectedCatIds = [],
            EnableComment = true,
            EditorContent = "Hello world",
            PostStatus = postStatus,
            ContentType = "html",
            Featured = false,
            FeedIncluded = true,
            Tags = string.Empty,
            LanguageCode = "en-us",
            Abstract = "Abstract",
            Keywords = string.Empty
        };
    }

    private static PostEntity CreatePostEntity(Guid id, PostStatus status, string slug, DateTime? pubDateUtc = null)
    {
        return new PostEntity
        {
            Id = id,
            Title = "Existing Post",
            Slug = slug,
            Author = "Author",
            PostContent = "Content",
            CommentEnabled = true,
            CreateTimeUtc = DateTime.UtcNow.AddDays(-1),
            LastModifiedUtc = DateTime.UtcNow.AddDays(-1),
            ContentAbstract = "Abstract",
            ContentLanguageCode = "en-us",
            IsFeedIncluded = true,
            PubDateUtc = pubDateUtc,
            PostStatus = status,
            IsDeleted = false,
            RouteLink = pubDateUtc.HasValue ? $"{pubDateUtc:yyyy/M/d}/{slug}" : null,
            ContentType = "html"
        };
    }
}
