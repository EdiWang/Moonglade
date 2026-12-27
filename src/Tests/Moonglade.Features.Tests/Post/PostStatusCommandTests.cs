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
    private static ChangeScheduleCommandHandler ScheduleHandler(BlogDbContext db, TimeProvider? clock = null,
        IEventMediator? events = null) =>
        new(db, events ?? Mock.Of<IEventMediator>(), clock ?? TimeProvider.System, Mock.Of<ILogger<ChangeScheduleCommandHandler>>());

    [Fact]
    public async Task Schedule_EventFailureAfterSave_LogsAndReturnsChanged()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "event-failure");
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var failure = new InvalidOperationException("Cache invalidation failed");
        var events = new Mock<IEventMediator>();
        events.Setup(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), It.IsAny<EventMediationSettings>(), CancellationToken.None))
            .ThrowsAsync(failure);
        var logger = new Mock<ILogger<ChangeScheduleCommandHandler>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var handler = new ChangeScheduleCommandHandler(db, events.Object, TimeProvider.System, logger.Object);
        var target = DateTime.UtcNow.AddDays(1);
        var command = new ChangeScheduleCommand(post.Id, ScheduleAction.Schedule, null, post.LastModifiedUtc, target);

        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(command, ct));
        Assert.Equal(target, (await db.Post.AsNoTracking().SingleAsync(ct)).ScheduledPublishTimeUtc);
        var error = Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log) &&
            Equals(call.Arguments[0], LogLevel.Error));
        var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(error.Arguments[2]);
        Assert.Contains(fields, field => field.Key == "PostId" && Equals(field.Value, post.Id));
        Assert.Contains(fields, field => field.Key == "FailureType" && Equals(field.Value, failure.GetType().Name));
    }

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
    [InlineData(ScheduleAction.Recycle, PostStatus.Draft, true)]
    public async Task ScheduleActions_RequireTheOriginalActiveSchedule(ScheduleAction action, PostStatus expected, bool deleted)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "scheduled");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = ScheduleHandler(db);
        var command = new ChangeScheduleCommand(post.Id, action, post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command with { ExpectedModifiedUtc = null }, ct));
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command with { ExpectedScheduleUtc = null }, ct));
        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(command, ct));
        Assert.Equal(expected, post.PostStatus);
        Assert.Equal(deleted, post.IsDeleted);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Equal(action == ScheduleAction.Publish, post.PubDateUtc.HasValue);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command, ct));
    }

    [Theory]
    [InlineData(PostStatus.Draft, true, false)]
    [InlineData(PostStatus.Draft, false, true)]
    [InlineData(PostStatus.Published, false, false)]
    public async Task PublishPostCommand_RejectsIneligiblePosts(PostStatus status, bool scheduled, bool deleted)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), status, "ineligible");
        var time = scheduled ? DateTime.UtcNow.AddDays(1) : (DateTime?)null;
        post.ScheduledPublishTimeUtc = time;
        post.IsDeleted = deleted;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var events = new Mock<IEventMediator>();
        var handler = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), events.Object);
        await Assert.ThrowsAsync<PostChangedException>(() => handler.HandleAsync(new PublishPostCommand(post.Id), ct));
        Assert.Empty(events.Invocations);
        await db.Entry(post).ReloadAsync(ct);
        Assert.Equal(status, post.PostStatus);
        Assert.Equal(time, post.ScheduledPublishTimeUtc);
        Assert.Equal(deleted, post.IsDeleted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task PublishNow_CacheFailure_HandsOffCommittedSnapshot(bool scheduled, bool returning)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "manual",
            returning ? new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc) : null);
        if (scheduled) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        var previous = post.LastModifiedUtc;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var events = new Mock<IEventMediator>();
        PostEntity? committed = null;
        events.Setup(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), It.IsAny<EventMediationSettings>(), CancellationToken.None))
            .Returns(async () =>
            {
                committed = await db.Post.AsNoTracking().SingleAsync(ct);
                post.PostContent = "changed by cache";
                post.RouteLink = "changed";
                throw new InvalidOperationException("cache unavailable");
            });

        if (scheduled)
            Assert.Equal(ScheduleResult.Changed, await ScheduleHandler(db, events: events.Object).HandleAsync(
                new(post.Id, ScheduleAction.Publish, post.ScheduledPublishTimeUtc, previous, null), ct));
        else
            await new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), events.Object)
                .HandleAsync(new(post.Id), ct);

        Assert.NotNull(committed);
        Assert.Equal(PostStatus.Published, committed.PostStatus);
        Assert.Equal([typeof(PostChangedEvent), typeof(PostPublishedEvent)],
            events.Invocations.Select(call => call.Arguments[0]!.GetType()));
        var notice = Assert.IsType<PostPublishedEvent>(events.Invocations[1].Arguments[0]);
        Assert.Equal(new PostPublication(post.Id, committed.RouteLink!, "Content", !returning, previous), notice.Post);
        Assert.Equal(CancellationToken.None, events.Invocations[1].Arguments[2]);
    }

    [Theory]
    [InlineData(ScheduleAction.Schedule)]
    [InlineData(ScheduleAction.Reschedule)]
    [InlineData(ScheduleAction.Cancel)]
    [InlineData(ScheduleAction.Recycle)]
    [InlineData(ScheduleAction.Publish)]
    public async Task Schedule_NonPublication_DoesNotNotify(ScheduleAction action)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "silent");
        if (action != ScheduleAction.Schedule) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var events = new Mock<IEventMediator>();
        var stale = action == ScheduleAction.Publish;
        var result = await ScheduleHandler(db, events: events.Object).HandleAsync(new(post.Id, action,
            post.ScheduledPublishTimeUtc, stale ? null : post.LastModifiedUtc, DateTime.UtcNow.AddDays(2), Guid.NewGuid()), ct);
        Assert.Equal(stale ? ScheduleResult.Conflict : ScheduleResult.Changed, result);
        Assert.DoesNotContain(events.Invocations, call => call.Arguments[0] is PostPublishedEvent or ScheduledPostsPublishedEvent);
    }

    [Fact]
    public async Task PublishPostCommand_SetsCurrentPublishDateForPlainDraft()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Draft, "test-post");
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
    public async Task UnpublishPostCommand_PreservesDateAndRouteOnRepublish()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var published = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        db.Post.Add(CreatePostEntity(postId, PostStatus.Published, "published-post", published));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new UnpublishPostCommandHandler(db, Mock.Of<ILogger<UnpublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        var before = DateTime.UtcNow;

        await handler.HandleAsync(new UnpublishPostCommand(postId), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Equal(published, post.PubDateUtc);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Equal("2024/1/2/published-post", post.RouteLink);
        Assert.NotNull(post.LastModifiedUtc);
        Assert.InRange(post.LastModifiedUtc.Value, before, after);

        var publish = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        await publish.HandleAsync(new PublishPostCommand(postId), TestContext.Current.CancellationToken);
        await db.Entry(post).ReloadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(published, post.PubDateUtc);
        Assert.Equal("2024/1/2/published-post", post.RouteLink);
    }

    [Fact]
    public async Task ChangeScheduleCommand_Cancel_ClearsSchedule()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var post = CreatePostEntity(postId, PostStatus.Draft, "scheduled-post");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddHours(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = ScheduleHandler(db);
        var before = DateTime.UtcNow;

        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(new ChangeScheduleCommand(postId,
            ScheduleAction.Cancel, post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null), TestContext.Current.CancellationToken));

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
    public async Task ChangeScheduleCommand_CancelPublished_DoesNotModifyPost()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var pubDate = DateTime.UtcNow.AddDays(-1);
        db.Post.Add(CreatePostEntity(postId, PostStatus.Published, "published-post", pubDate));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = ScheduleHandler(db);

        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(new ChangeScheduleCommand(postId,
            ScheduleAction.Cancel, null, db.Post.Local.Single().LastModifiedUtc, null), TestContext.Current.CancellationToken));

        var post = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(pubDate, post.PubDateUtc);
        Assert.NotNull(post.RouteLink);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData(ScheduleAction.Schedule, 2, "Title", "Body", "slug", " ")]
    [InlineData(ScheduleAction.Reschedule, 2, "Title", "Body", "slug", " ")]
    [InlineData(ScheduleAction.Reschedule, 1, "Title", "Body", "slug", " ")]
    [InlineData(ScheduleAction.Schedule, 2, " ", "Body", "slug", "Summary")]
    [InlineData(ScheduleAction.Schedule, 2, "Title", "<p>&nbsp;</p>", "slug", "Summary")]
    [InlineData(ScheduleAction.Schedule, 2, "Title", "Body", "bad slug", "Summary")]
    public async Task Schedule_InvalidContent_RejectsBeforeChangingSchedule(ScheduleAction action, int days,
        string title, string body, string slug, string summary)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var now = new DateTime(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, slug);
        post.Title = title;
        post.PostContent = body;
        post.ContentType = "html";
        post.ContentAbstract = summary;
        post.LastModifiedUtc = now.AddDays(-1);
        if (action == ScheduleAction.Reschedule) post.ScheduledPublishTimeUtc = now.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var command = new ChangeScheduleCommand(post.Id, action, post.ScheduledPublishTimeUtc,
            post.LastModifiedUtc, now.AddDays(days));

        var error = await Assert.ThrowsAsync<InvalidPostContentException>(() =>
            ScheduleHandler(db, new FixedClock(now)).HandleAsync(command, ct));

        Assert.False(error.IsDraft);
        Assert.False(db.ChangeTracker.HasChanges());
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Equal(command.ExpectedScheduleUtc, saved.ScheduledPublishTimeUtc);
        Assert.Equal(command.ExpectedModifiedUtc, saved.LastModifiedUtc);
    }

    [Fact]
    public async Task Schedule_RequiresFutureUtc()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var now = new DateTime(2030, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "plain");
        post.LastModifiedUtc = null;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = ScheduleHandler(db, new FixedClock(now));
        var command = new ChangeScheduleCommand(post.Id, ScheduleAction.Schedule, null, null, now.AddTicks(1));
        foreach (var invalid in new DateTime?[]
        {
            null, now.AddTicks(-1), now, DateTime.SpecifyKind(now.AddHours(1), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(now.AddHours(1), DateTimeKind.Local)
        })
        {
            Assert.Equal(ScheduleResult.InvalidTime, await handler.HandleAsync(command with { NewTimeUtc = invalid }, ct));
            Assert.Null(post.ScheduledPublishTimeUtc);
            Assert.Null(post.LastModifiedUtc);
        }

        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(command, ct));
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(now.AddTicks(1), saved.ScheduledPublishTimeUtc);
        Assert.Equal(now, saved.LastModifiedUtc);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Null(saved.PubDateUtc);
        Assert.False(saved.IsDeleted);
    }

    [Theory]
    [InlineData(PostStatus.Published, false, false)]
    [InlineData(PostStatus.Draft, true, false)]
    [InlineData(PostStatus.Draft, false, true)]
    public async Task Schedule_RejectsIneligiblePosts(PostStatus status, bool deleted, bool scheduled)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), status, "ineligible");
        post.IsDeleted = deleted;
        if (scheduled) post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = ScheduleHandler(db);
        var command = new ChangeScheduleCommand(post.Id, ScheduleAction.Schedule, post.ScheduledPublishTimeUtc,
            post.LastModifiedUtc, DateTime.UtcNow.AddDays(2));
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command, ct));
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(command.ExpectedScheduleUtc, saved.ScheduledPublishTimeUtc);
        Assert.Equal(command.ExpectedModifiedUtc, saved.LastModifiedUtc);
    }

    [Theory]
    [InlineData(ScheduleAction.Publish)]
    [InlineData(ScheduleAction.Recycle)]
    [InlineData(ScheduleAction.Cancel)]
    public async Task ExistingActions_RejectPlainDraft(ScheduleAction action)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "plain");
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var handler = ScheduleHandler(db);
        var command = new ChangeScheduleCommand(post.Id, action, null, post.LastModifiedUtc, null);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(command, ct));
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.False(saved.IsDeleted);
        Assert.Equal(command.ExpectedModifiedUtc, saved.LastModifiedUtc);
    }

    [Fact]
    public async Task ChangeScheduleCommand_Reschedule_RequiresDifferentFutureTime()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var scheduledTime = DateTime.UtcNow.AddHours(1);
        var post = CreatePostEntity(postId, PostStatus.Draft, "scheduled-post");
        post.ScheduledPublishTimeUtc = scheduledTime;
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = ScheduleHandler(db);
        var ct = TestContext.Current.CancellationToken;
        var command = new ChangeScheduleCommand(postId, ScheduleAction.Reschedule, scheduledTime, post.LastModifiedUtc, scheduledTime);
        Assert.Equal(ScheduleResult.Unchanged, await handler.HandleAsync(command, ct));
        Assert.Equal(ScheduleResult.InvalidTime, await handler.HandleAsync(command with { NewTimeUtc = scheduledTime.AddDays(-1) }, ct));
        Assert.Equal(ScheduleResult.Changed, await handler.HandleAsync(command with { NewTimeUtc = scheduledTime.AddHours(3) }, ct));

        var savedPost = await db.Post.SingleAsync(p => p.Id == postId, TestContext.Current.CancellationToken);
        Assert.Equal(scheduledTime.AddHours(3), savedPost.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task ChangeScheduleCommand_ReschedulePlainDraft_DoesNotModifyPost()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId, PostStatus.Draft, "draft-post"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = ScheduleHandler(db);
        Assert.Equal(ScheduleResult.Conflict, await handler.HandleAsync(new ChangeScheduleCommand(postId,
            ScheduleAction.Reschedule, null, db.Post.Local.Single().LastModifiedUtc, DateTime.UtcNow.AddDays(1)),
            TestContext.Current.CancellationToken));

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
    [InlineData(-2)]
    [InlineData(2)]
    public async Task RecycleScheduledDraft_ClearsScheduleAndRequiresExactRestoreVersion(int offsetHours)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "past");
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddHours(offsetHours);
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var events = Mock.Of<IEventMediator>();
        var actor = Guid.NewGuid();
        var schedule = ScheduleHandler(db, events: events);
        await schedule.HandleAsync(new ChangeScheduleCommand(post.Id, ScheduleAction.Recycle,
            post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null, actor), ct);
        Assert.Equal(actor, post.DeletedByAccountId);
        Assert.Equal(DateTimeKind.Utc, post.DeletedAtUtc?.Kind);
        Assert.Null(post.ScheduledPublishTimeUtc);
        var restore = new RestorePostCommandHandler(db, Mock.Of<ILogger<RestorePostCommandHandler>>(), events, TimeProvider.System);
        await Assert.ThrowsAsync<RecycleBinChangedException>(() =>
            restore.HandleAsync(new RestorePostCommand(post.Id, post.DeletedAtUtc?.AddSeconds(-1)), ct));
        Assert.Equal(PostStatus.Draft, await restore.HandleAsync(new RestorePostCommand(post.Id, post.DeletedAtUtc), ct));
        Assert.False(post.IsDeleted);
        Assert.Null(post.DeletedAtUtc);
        Assert.Null(post.DeletedByAccountId);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Null(post.PubDateUtc);
        Assert.Null(post.RouteLink);
    }

    [Fact]
    public async Task RestorePublished_PreservesOriginalRouteAndDateThroughRepublish()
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
        Assert.Equal(PostStatus.Draft, await handler.HandleAsync(new RestorePostCommand(post.Id), ct));
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Equal("original", post.RouteLink);
        Assert.Equal(published, post.PubDateUtc);
        var publish = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        await publish.HandleAsync(new PublishPostCommand(post.Id), ct);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(published, post.PubDateUtc);
        Assert.Equal("original", post.RouteLink);
    }

    [Theory]
    [InlineData(RecycleBinAction.Restore)]
    [InlineData(RecycleBinAction.Destroy)]
    public async Task RecycleBinSelection_SkipsChangedAndActivePosts(RecycleBinAction action)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var now = DateTime.UtcNow;
        var published = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "original", now.AddDays(-2));
        var expired = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "expired");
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
        Assert.Equal($"{now.AddDays(-2):yyyy/M/d}/original", published.RouteLink);
        Assert.Equal(now.AddDays(-2), published.PubDateUtc);
        Assert.Equal(PostStatus.Draft, published.PostStatus);
    }

    [Fact]
    public async Task PublishPostCommand_RecycledRouteCollision_SuffixesNewPublisher()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var published = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var deleted = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "shared", published);
        deleted.IsDeleted = true;
        deleted.DeletedAtUtc = published.AddMinutes(10);
        var active = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "shared", published.AddHours(1));
        active.RouteLink = null;
        db.Post.AddRange(deleted, active);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var handler = new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>());
        await handler.HandleAsync(new PublishPostCommand(active.Id), ct);
        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var owner = saved[active.Id];
        Assert.False(owner.IsDeleted);
        Assert.Equal(PostStatus.Published, owner.PostStatus);
        Assert.Matches(@"^shared-[^/\s]+$", owner.Slug);
        Assert.Equal($"2024/1/2/{owner.Slug}", owner.RouteLink);
        var reserved = saved[deleted.Id];
        Assert.True(reserved.IsDeleted);
        Assert.Equal(published, reserved.PubDateUtc);
        Assert.Equal("shared", reserved.Slug);
        Assert.Equal("2024/1/2/shared", reserved.RouteLink);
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
