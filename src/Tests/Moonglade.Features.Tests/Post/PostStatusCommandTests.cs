using LiteBus.Events.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moq;

namespace Moonglade.Features.Tests.Post;

public class PostStatusCommandTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Theory]
    [InlineData(ScheduleAction.Cancel, PostStatus.Draft, false)]
    [InlineData(ScheduleAction.Publish, PostStatus.Published, false)]
    [InlineData(ScheduleAction.Recycle, PostStatus.Scheduled, true)]
    public async Task ScheduleActions_RequireTheOriginalActiveSchedule(ScheduleAction action, PostStatus expected, bool deleted)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Scheduled, "scheduled");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = new ChangeScheduleCommandHandler(db, Mock.Of<IEventMediator>(), TimeProvider.System);
        var command = new ChangeScheduleCommand(post.Id, action, post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command with { ExpectedModifiedUtc = null }, ct));
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command with { ExpectedScheduleUtc = null }, ct));
        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(command, ct));
        Assert.Equal(expected, post.PostStatus);
        Assert.Equal(deleted, post.IsDeleted);
        Assert.Equal(action == ScheduleAction.Publish, post.PubDateUtc.HasValue);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command, ct));
    }

    [Theory]
    [InlineData(PostStatus.Draft)]
    [InlineData(PostStatus.Scheduled)]
    [InlineData(PostStatus.Published)]
    public async Task PublishPostCommand_SetsCurrentPublishDateAndClearsSchedule(PostStatus previousStatus)
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, previousStatus, "test-post",
            previousStatus == PostStatus.Published ? DateTime.UtcNow.AddDays(-1) : null);
        post.ScheduledPublishTimeUtc = previousStatus == PostStatus.Scheduled ? DateTime.UtcNow.AddDays(1) : null;
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var handler = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        var before = DateTime.UtcNow;

        await handler.HandleAsync(new PublishPostCommand(postId), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        await db.Entry(post).ReloadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.NotNull(post.PubDateUtc);
        Assert.InRange(post.PubDateUtc.Value, before, after);
        Assert.Equal(post.PubDateUtc, post.LastModifiedUtc);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Equal($"{post.PubDateUtc:yyyy/M/d}/test-post", post.RouteLink);
    }

    [Fact]
    public async Task DeletePostCommand_SoftDelete_SetsIsDeleted()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId, PostStatus.Published, "published-post", DateTime.UtcNow.AddDays(-1)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeletePostCommandHandler(db, Mock.Of<ILogger<DeletePostCommandHandler>>(), Mock.Of<IEventMediator>());

        await handler.HandleAsync(new DeletePostCommand(postId, SoftDelete: true), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.True(post.IsDeleted);
    }

    [Fact]
    public async Task DeletePostCommand_HardDelete_RemovesPost()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Published, "published-post", DateTime.UtcNow.AddDays(-1));
        post.IsDeleted = true;
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeletePostCommandHandler(db, Mock.Of<ILogger<DeletePostCommandHandler>>(), Mock.Of<IEventMediator>());

        await handler.HandleAsync(new DeletePostCommand(postId), TestContext.Current.CancellationToken);

        Assert.Empty(await db.Post.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestorePostCommand_SetsIsDeletedFalse()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Published, "deleted-post", DateTime.UtcNow.AddDays(-1));
        post.IsDeleted = true;
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new RestorePostCommandHandler(db, Mock.Of<ILogger<RestorePostCommandHandler>>(), Mock.Of<IEventMediator>(), TimeProvider.System);

        await handler.HandleAsync(new RestorePostCommand(postId), TestContext.Current.CancellationToken);

        var restoredPost = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.False(restoredPost.IsDeleted);
    }

    [Fact]
    public async Task UnpublishPostCommand_ClearsPublishStateAndRouteLink()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId, PostStatus.Published, "published-post", DateTime.UtcNow.AddDays(-1)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new UnpublishPostCommandHandler(db, Mock.Of<ILogger<UnpublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        var before = DateTime.UtcNow;

        await handler.HandleAsync(new UnpublishPostCommand(postId), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Null(post.PubDateUtc);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Null(post.RouteLink);
        Assert.NotNull(post.LastModifiedUtc);
        Assert.InRange(post.LastModifiedUtc.Value, before, after);
    }

    [Fact]
    public async Task CancelScheduleCommand_ScheduledPost_ReturnsPostToDraft()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Scheduled, "scheduled-post");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddHours(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new CancelScheduleCommandHandler(db, Mock.Of<ILogger<CancelScheduleCommandHandler>>(), Mock.Of<IEventMediator>());
        var before = DateTime.UtcNow;

        await handler.HandleAsync(new CancelScheduleCommand(postId), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        var savedPost = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Draft, savedPost.PostStatus);
        Assert.Null(savedPost.ScheduledPublishTimeUtc);
        Assert.Null(savedPost.PubDateUtc);
        Assert.Null(savedPost.RouteLink);
        Assert.NotNull(savedPost.LastModifiedUtc);
        Assert.InRange(savedPost.LastModifiedUtc.Value, before, after);
    }

    [Fact]
    public async Task CancelScheduleCommand_NonScheduledPost_DoesNotModifyPost()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var pubDate = DateTime.UtcNow.AddDays(-1);
        db.Post.Add(CreatePostEntity(postId, PostStatus.Published, "published-post", pubDate));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new CancelScheduleCommandHandler(db, Mock.Of<ILogger<CancelScheduleCommandHandler>>(), Mock.Of<IEventMediator>());

        await handler.HandleAsync(new CancelScheduleCommand(postId), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(pubDate, post.PubDateUtc);
        Assert.NotNull(post.RouteLink);
    }

    [Fact]
    public async Task PostponePostCommand_ScheduledPost_AddsHoursToScheduledTime()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var scheduledTime = DateTime.UtcNow.AddHours(1);
        var post = CreatePostEntity(postId, PostStatus.Scheduled, "scheduled-post");
        post.ScheduledPublishTimeUtc = scheduledTime;
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new PostponePostCommandHandler(db, Mock.Of<ILogger<PostponePostCommandHandler>>(), Mock.Of<IEventMediator>());

        await handler.HandleAsync(new PostponePostCommand(postId, 3), TestContext.Current.CancellationToken);

        var savedPost = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(scheduledTime.AddHours(3), savedPost.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task PostponePostCommand_DraftPost_DoesNotModifyPost()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId, PostStatus.Draft, "draft-post"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new PostponePostCommandHandler(db, Mock.Of<ILogger<PostponePostCommandHandler>>(), Mock.Of<IEventMediator>());

        await handler.HandleAsync(new PostponePostCommand(postId, 3), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task EmptyRecycleBinCommand_RejectsSubstitutedPostsEvenWhenCountsMatch()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "new-in-bin");
        post.IsDeleted = true;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var events = new Mock<IEventMediator>(MockBehavior.Strict);
        var handler = new EmptyRecycleBinCommandHandler(db, Mock.Of<ILogger<EmptyRecycleBinCommandHandler>>(), events.Object);
        var stale = EmptyRecycleBinCommand.Version([new DeletedPostVersion(Guid.NewGuid(), null)]);
        await Assert.ThrowsAsync<RecycleBinChangedException>(() => handler.HandleAsync(new EmptyRecycleBinCommand(stale), ct));
        Assert.True(await db.Post.AnyAsync(p => p.Id == post.Id && p.IsDeleted, ct));
    }

    [Fact]
    public async Task EmptyRecycleBinCommand_DeletesOnlyDeletedPostsAndReturnsDeletedIds()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        var deletedPostId = Guid.NewGuid();
        var activePostId = Guid.NewGuid();
        var deletedPost = CreatePostEntity(deletedPostId, PostStatus.Published, "deleted-post", DateTime.UtcNow.AddDays(-2));
        deletedPost.IsDeleted = true;
        db.Post.Add(deletedPost);
        db.Post.Add(CreatePostEntity(activePostId, PostStatus.Published, "active-post", DateTime.UtcNow.AddDays(-1)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new EmptyRecycleBinCommandHandler(db, Mock.Of<ILogger<EmptyRecycleBinCommandHandler>>(), Mock.Of<IEventMediator>());

        var result = await handler.HandleAsync(new EmptyRecycleBinCommand(), TestContext.Current.CancellationToken);

        Assert.Equal([deletedPostId], result);
        var remainingPost = await db.Post.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(activePostId, remainingPost.Id);
    }

    [Theory]
    [InlineData(RestoreMode.Automatic, PostStatus.Draft)]
    [InlineData(RestoreMode.Publish, PostStatus.Published)]
    [InlineData(RestoreMode.Reschedule, PostStatus.Scheduled)]
    public async Task RestoreExpiredSchedule_UsesExplicitModeAndClearsDeletion(RestoreMode mode, PostStatus expected)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Scheduled, "past");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddHours(-2);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var events = Mock.Of<IEventMediator>();
        var actor = Guid.NewGuid();
        var schedule = new ChangeScheduleCommandHandler(db, events, TimeProvider.System);
        await schedule.HandleAsync(new ChangeScheduleCommand(post.Id, ScheduleAction.Recycle,
            post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null, actor), ct);
        Assert.Equal(actor, post.DeletedByAccountId);
        Assert.Equal(DateTimeKind.Utc, post.DeletedAtUtc?.Kind);
        var restore = new RestorePostCommandHandler(db, Mock.Of<ILogger<RestorePostCommandHandler>>(), events, TimeProvider.System);
        await Assert.ThrowsAsync<RecycleBinChangedException>(() =>
            restore.HandleAsync(new RestorePostCommand(post.Id, RestoreMode.Original), ct));
        var future = DateTime.UtcNow.AddDays(1);
        Assert.Equal(expected, await restore.HandleAsync(new RestorePostCommand(post.Id, mode, future), ct));
        Assert.False(post.IsDeleted);
        Assert.Null(post.DeletedAtUtc);
        Assert.Null(post.DeletedByAccountId);
        Assert.Equal(expected == PostStatus.Scheduled ? future : (DateTime?)null, post.ScheduledPublishTimeUtc);
        Assert.Equal(expected == PostStatus.Published, post.PubDateUtc.HasValue);
        Assert.Equal(expected == PostStatus.Published, !string.IsNullOrEmpty(post.RouteLink));
    }

    [Theory]
    [InlineData(RestoreMode.Original)]
    [InlineData(RestoreMode.Draft)]
    public async Task RestorePublished_PreservesOriginalOrClearsRouteForNewDraft(RestoreMode mode)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var published = DateTime.UtcNow.AddYears(-1);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "test", published);
        post.RouteLink = "original";
        post.IsDeleted = true;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = new RestorePostCommandHandler(db, Mock.Of<ILogger<RestorePostCommandHandler>>(), Mock.Of<IEventMediator>(), TimeProvider.System);
        await handler.HandleAsync(new RestorePostCommand(post.Id, mode), ct);
        Assert.Equal(mode == RestoreMode.Draft ? null : "original", post.RouteLink);
        Assert.Equal(mode == RestoreMode.Draft ? (DateTime?)null : published, post.PubDateUtc);
        if (mode == RestoreMode.Draft)
        {
            var publish = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
            await publish.HandleAsync(new PublishPostCommand(post.Id), ct);
            Assert.True(post.PubDateUtc > published);
            Assert.NotEqual("original", post.RouteLink);
        }
    }

    [Theory]
    [InlineData(RecycleBinAction.Restore)]
    [InlineData(RecycleBinAction.RestoreDraft)]
    [InlineData(RecycleBinAction.Destroy)]
    public async Task RecycleBinSelection_SkipsChangedAndActivePosts(RecycleBinAction action)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var now = DateTime.UtcNow;
        var published = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "original", now.AddDays(-2));
        var expired = CreatePostEntity(Guid.NewGuid(), PostStatus.Scheduled, "expired");
        expired.ScheduledPublishTimeUtc = now.AddHours(-1);
        var changed = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "changed");
        var active = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "active");
        published.IsDeleted = expired.IsDeleted = changed.IsDeleted = true;
        expired.DeletedAtUtc = changed.DeletedAtUtc = now;
        db.Post.AddRange(published, expired, changed, active);
        await db.SaveChangesAsync(ct);

        var handler = new BulkRecycleBinCommandHandler(db, Mock.Of<IEventMediator>(), TimeProvider.System);
        var result = await handler.HandleAsync(new BulkRecycleBinCommand(
            [new(published.Id, null), new(expired.Id, now), new(changed.Id, now.AddDays(-1)), new(active.Id, null)], action), ct);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(2, result.ChangedIds.Length);
        Assert.True(changed.IsDeleted);
        Assert.False(active.IsDeleted);
        if (action == RecycleBinAction.Destroy)
        {
            Assert.Equal(2, await db.Post.CountAsync(ct));
            return;
        }

        Assert.False(published.IsDeleted);
        Assert.False(expired.IsDeleted);
        Assert.Null(expired.DeletedAtUtc);
        Assert.Null(expired.ScheduledPublishTimeUtc);
        Assert.Equal(PostStatus.Draft, expired.PostStatus);
        Assert.Equal(action == RecycleBinAction.Restore, published.RouteLink != null);
        Assert.Equal(action == RecycleBinAction.Restore ? PostStatus.Published : PostStatus.Draft, published.PostStatus);
    }

    [Fact]
    public async Task RestorePostCommand_PublicRouteCollision_SuffixesRestoredPost()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var published = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var deleted = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "shared", published);
        deleted.IsDeleted = true;
        deleted.DeletedAtUtc = published.AddMinutes(10);
        var active = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "shared", published.AddHours(1));
        db.Post.AddRange(deleted, active);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var handler = new RestorePostCommandHandler(db, Mock.Of<ILogger<RestorePostCommandHandler>>(),
            Mock.Of<IEventMediator>(), TimeProvider.System);

        var status = await handler.HandleAsync(new RestorePostCommand(deleted.Id, RestoreMode.Original), ct);

        Assert.Equal(PostStatus.Published, status);
        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var owner = saved[active.Id];
        Assert.False(owner.IsDeleted);
        Assert.Equal(PostStatus.Published, owner.PostStatus);
        Assert.Equal("shared", owner.Slug);
        Assert.Equal("2024/1/2/shared", owner.RouteLink);
        var restored = saved[deleted.Id];
        Assert.False(restored.IsDeleted);
        Assert.Equal(PostStatus.Published, restored.PostStatus);
        Assert.Equal(published, restored.PubDateUtc);
        Assert.Matches(@"^shared-[^/\s]+$", restored.Slug);
        Assert.Equal($"2024/1/2/{restored.Slug}", restored.RouteLink);
    }

    private static PostEntity CreatePostEntity(Guid id, PostStatus status, string slug, DateTime? pubDateUtc = null)
    {
        return new PostEntity
        {
            Id = id,
            Title = "Test Post",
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
