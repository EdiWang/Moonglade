using LiteBus.Events.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moq;
using System.Data.Common;

namespace Moonglade.Features.Tests.Post;

public partial class PublishScheduledPostCommandTests
{
    [Fact]
    public async Task HandleAsync_LeadingHyphenUnschedulesOnlyInvalidDraft()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var invalid = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "-post", DueCutoffUtc.UtcDateTime);
        var valid = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "1-post", DueCutoffUtc.UtcDateTime);
        db.Post.AddRange(invalid, valid);
        await db.SaveChangesAsync(ct);
        var notices = new List<IEvent>();
        var handler = new PublishScheduledPostCommandHandler(db,
            new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), RecordingEvents(notices).Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);

        Assert.Equal(1, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));
        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        AssertUnscheduledDraft(saved[invalid.Id]);
        Assert.Equal(PostStatus.Published, saved[valid.Id].PostStatus);
        var handoff = Assert.Single(notices.OfType<ScheduledPostsPublishedEvent>());
        Assert.Equal(valid.Id, Assert.Single(handoff.Posts).PostId);
    }

    [Fact]
    public async Task HandleAsync_IncompleteDueDraftDoesNotBlockOtherPostsOrPublishOnRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var valid = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "ready", DueCutoffUtc.UtcDateTime);
        var incomplete = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "bad slug", DueCutoffUtc.UtcDateTime);
        incomplete.ContentAbstract = "";
        db.Post.AddRange(valid, incomplete);
        await db.SaveChangesAsync(ct);
        var notices = new List<IEvent>();
        var logger = new Mock<ILogger<PublishScheduledPostCommandHandler>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var handler = new PublishScheduledPostCommandHandler(db,
            new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), RecordingEvents(notices).Object, logger.Object);

        Assert.Equal(1, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));
        db.ChangeTracker.Clear();
        Assert.Equal(PostStatus.Published, (await db.Post.SingleAsync(p => p.Id == valid.Id, ct)).PostStatus);
        AssertUnscheduledDraft(await db.Post.SingleAsync(p => p.Id == incomplete.Id, ct));
        Assert.Equal(0, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));
        var handoff = Assert.Single(notices.OfType<ScheduledPostsPublishedEvent>());
        Assert.Equal(valid.Id, Assert.Single(handoff.Posts).PostId);
        var warning = Assert.Single(ReadWarnings(logger));
        Assert.Equal(incomplete.Id, warning.Key);
        Assert.Equal(["InvalidSlug", "MissingSummary"], warning.Value);
    }

    [Fact]
    public async Task HandleAsync_MissingSummary_UnschedulesDraftAndWarnsOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "no-summary", DueCutoffUtc.UtcDateTime);
        post.ContentAbstract = " ";
        var empty = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "", DueCutoffUtc.UtcDateTime);
        empty.Title = " ";
        empty.PostContent = "<p><br></p>";
        db.Post.AddRange(post, empty);
        await db.SaveChangesAsync(ct);
        var notices = new List<IEvent>();
        var logger = new Mock<ILogger<PublishScheduledPostCommandHandler>>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var handler = new PublishScheduledPostCommandHandler(db,
            new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), RecordingEvents(notices).Object, logger.Object);

        Assert.Equal(0, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));
        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        AssertUnscheduledDraft(saved[post.Id]);
        AssertUnscheduledDraft(saved[empty.Id]);
        var warnings = ReadWarnings(logger);
        Assert.Equal(2, warnings.Count);
        Assert.Equal(["MissingSummary"], warnings[post.Id]);
        Assert.Equal(["EmptyBody", "InvalidSlug", "MissingTitle"], warnings[empty.Id]);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));
        Assert.IsType<PostChangedEvent>(Assert.Single(notices));
        Assert.Equal(2, ReadWarnings(logger).Count);
    }

    private static void AssertUnscheduledDraft(PostEntity post)
    {
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.False(post.IsDeleted);
        Assert.Null(post.ScheduledPublishTimeUtc);
        Assert.Null(post.PubDateUtc);
        Assert.Null(post.RouteLink);
        Assert.Equal(SuccessfulPublishTimeUtc.UtcDateTime, post.LastModifiedUtc);
    }

    private static Dictionary<Guid, string[]> ReadWarnings(Mock<ILogger<PublishScheduledPostCommandHandler>> logger)
    {
        var warnings = new Dictionary<Guid, string[]>();
        foreach (var call in logger.Invocations.Where(call => call.Method.Name == nameof(ILogger.Log) &&
                     call.Arguments[0] is LogLevel.Warning or LogLevel.Error or LogLevel.Critical))
        {
            Assert.Equal(LogLevel.Warning, call.Arguments[0]);
            Assert.Null(call.Arguments[3]);
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(call.Arguments[2]).ToDictionary();
            var id = Assert.IsType<Guid>(fields["PostId"]);
            var reasons = fields["Reasons"]!.ToString()!.Split(',', StringSplitOptions.TrimEntries);
            Assert.True(warnings.TryAdd(id, reasons.Order(StringComparer.Ordinal).ToArray()), $"Duplicate warning for {id}");
        }
        return warnings;
    }

    [Fact]
    public async Task HandleAsync_BatchPublicRouteCollision_SuffixesOnePost()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        db.Post.AddRange(
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "shared", DueCutoffUtc.UtcDateTime.AddDays(-1)),
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "shared", DueCutoffUtc.UtcDateTime));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var handler = new PublishScheduledPostCommandHandler(db,
            new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), Mock.Of<IEventMediator>(),
            NullLogger<PublishScheduledPostCommandHandler>.Instance);

        Assert.Equal(2, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));

        var posts = await db.Post.AsNoTracking().ToListAsync(ct);
        Assert.All(posts, post =>
        {
            Assert.False(post.IsDeleted);
            Assert.Equal(PostStatus.Published, post.PostStatus);
            Assert.Equal(SuccessfulPublishTimeUtc.UtcDateTime, post.PubDateUtc);
            Assert.Equal($"2026/8/15/{post.Slug}", post.RouteLink);
        });
        Assert.Single(posts, post => post.Slug == "shared");
        var duplicate = Assert.Single(posts, post => post.Slug != "shared");
        Assert.Matches(@"^shared-[^/\s]+$", duplicate.Slug);
    }

    [Fact]
    public async Task HandleAsync_SameDayCollision_PreservesScheduledRepublicationRoute()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var cutoff = DueCutoffUtc.UtcDateTime;
        var originalDate = cutoff.AddMinutes(-45);
        // The new draft would win both ID and due-time ordering without route priority.
        var fresh = CreatePostEntity(Guid.Parse("00000000-0000-0000-0000-000000000001"),
            PostStatus.Draft, "shared", cutoff.AddMinutes(-1));
        var returning = CreatePostEntity(Guid.Parse("00000000-0000-0000-0000-000000000002"),
            PostStatus.Draft, "shared", cutoff, originalDate);
        db.Post.AddRange(fresh, returning);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var notices = new List<IEvent>();
        var handler = ProbeHandler(db, RecordingEvents(notices).Object);
        Assert.Equal(2, await handler.HandleAsync(new PublishScheduledPostCommand(), ct));

        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        Assert.All(saved.Values, post =>
        {
            Assert.Equal(PostStatus.Published, post.PostStatus);
            Assert.Null(post.ScheduledPublishTimeUtc);
        });
        var owner = saved[returning.Id];
        Assert.Equal(originalDate, owner.PubDateUtc);
        Assert.Equal("shared", owner.Slug);
        Assert.Equal("2026/8/15/shared", owner.RouteLink);
        var newcomer = saved[fresh.Id];
        Assert.Equal(SuccessfulPublishTimeUtc.UtcDateTime, newcomer.PubDateUtc);
        Assert.Matches(@"^shared-[^/\s]+$", newcomer.Slug);
        Assert.Equal($"2026/8/15/{newcomer.Slug}", newcomer.RouteLink);
        var publications = Assert.Single(notices.OfType<ScheduledPostsPublishedEvent>()).Posts.ToDictionary(p => p.PostId);
        Assert.Equal(new PostPublication(fresh.Id, newcomer.RouteLink!, fresh.PostContent, true, fresh.LastModifiedUtc),
            publications[fresh.Id].Publication);
        Assert.Equal(new PostPublication(returning.Id, owner.RouteLink!, returning.PostContent, false, returning.LastModifiedUtc),
            publications[returning.Id].Publication);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_OverlappingWorkers_PublishesAndNotifiesOnce(bool retryHasWinner)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        await using var winnerDb = new BlogDbContext(options);
        await winnerDb.Database.EnsureCreatedAsync(ct);
        var cutoff = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "overlap", cutoff.UtcDateTime);
        winnerDb.Post.Add(post);
        var remaining = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "remaining", cutoff.UtcDateTime.AddSeconds(1));
        if (retryHasWinner) winnerDb.Post.Add(remaining);
        await winnerDb.SaveChangesAsync(ct);

        var staleSaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeStale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pause = new PublicationTransactionProbe(async token =>
        {
            staleSaving.TrySetResult();
            await resumeStale.Task.WaitAsync(token);
        });
        await using var staleDb = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>(options)
            .AddInterceptors(pause).Options);
        var winnerEvents = new List<IEvent>();
        var staleEvents = new List<IEvent>();
        var winner = new PublishScheduledPostCommandHandler(winnerDb,
            new SequenceTimeProvider(cutoff, cutoff), RecordingEvents(winnerEvents).Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);
        var stale = new PublishScheduledPostCommandHandler(staleDb,
            new SequenceTimeProvider(cutoff.AddSeconds(1), cutoff.AddSeconds(2)), RecordingEvents(staleEvents).Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);

        var staleResult = stale.HandleAsync(new(), ct);
        try
        {
            await staleSaving.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(1, await winner.HandleAsync(new(), ct));
            if (retryHasWinner)
            {
                remaining.PostContent = "Updated before retry";
                remaining.LastModifiedUtc = cutoff.UtcDateTime;
                await winnerDb.SaveChangesAsync(ct);
            }
        }
        finally
        {
            resumeStale.TrySetResult();
        }

        Assert.Equal(retryHasWinner ? 1 : 0, await staleResult);
        if (retryHasWinner)
        {
            Assert.Equal([typeof(PostChangedEvent), typeof(ScheduledPostsPublishedEvent)], staleEvents.Select(e => e.GetType()));
            var retried = Assert.Single(Assert.IsType<ScheduledPostsPublishedEvent>(staleEvents[1]).Posts);
            Assert.Equal(remaining.Id, retried.PostId);
            Assert.Equal(new PostPublication(remaining.Id, "2027/1/1/remaining", "Updated before retry", true,
                cutoff.UtcDateTime), retried.Publication);
        }
        else Assert.Empty(staleEvents);
        var publication = Assert.Single(Assert.Single(winnerEvents.OfType<ScheduledPostsPublishedEvent>()).Posts);
        Assert.Equal(post.Id, publication.PostId);
        Assert.Equal(cutoff.UtcDateTime, publication.PublishedTimeUtc);
        var saved = await winnerDb.Post.AsNoTracking().SingleAsync(p => p.Id == post.Id, ct);
        Assert.Equal("2026/12/31/overlap", saved.RouteLink);
        Assert.Equal(new PostPublication(post.Id, saved.RouteLink!, post.PostContent, true, post.LastModifiedUtc),
            publication.Publication);
        Assert.Equal(cutoff.UtcDateTime, saved.PubDateUtc);
    }

    [Fact]
    public async Task HandleAsync_MixedEligibility_UsesCutoffAndExecutionTimeAndDoesNotRepeat()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var cutoff = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var execution = cutoff.AddSeconds(2);
        var before = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "before", cutoff.UtcDateTime.AddTicks(-1));
        var at = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "at", cutoff.UtcDateTime);
        before.Title = "Before title";
        at.Title = "At title";
        PostEntity[] ineligible =
        [
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "after", cutoff.UtcDateTime.AddTicks(1)),
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "null"),
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "deleted", cutoff.UtcDateTime.AddMinutes(-1)),
            CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "draft", null, cutoff.UtcDateTime.AddDays(-1)),
            CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "published", cutoff.UtcDateTime.AddMinutes(-1), cutoff.UtcDateTime.AddDays(-1))
        ];
        ineligible[2].IsDeleted = true;
        db.Post.AddRange([before, at, .. ineligible]);
        await db.SaveChangesAsync(ct);
        var untouched = ineligible.Select(State).ToArray();
        var modified = new BlogConfigurationEntity { CfgKey = "B4-count", CfgValue = "retained", LastModifiedTimeUtc = cutoff.UtcDateTime };
        db.BlogConfiguration.Add(modified);
        var due = new[] { (before.Id, before.Slug, before.LastModifiedUtc), (at.Id, at.Slug, at.LastModifiedUtc) };
        var notices = new List<IEvent>();
        var events = RecordingEvents(notices);
        var handler = new PublishScheduledPostCommandHandler(db, new SequenceTimeProvider(cutoff, execution), events.Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);

        Assert.Equal(2, await handler.HandleAsync(new(), ct));
        Assert.Equal("retained", (await db.BlogConfiguration.AsNoTracking().SingleAsync(c => c.CfgKey == "B4-count", ct)).CfgValue);

        Assert.Equal([typeof(PostChangedEvent), typeof(ScheduledPostsPublishedEvent)], notices.Select(item => item.GetType()));
        var publications = Assert.IsType<ScheduledPostsPublishedEvent>(notices[1]).Posts;
        Assert.Equal(new[] { (before.Id, "Before title", execution.UtcDateTime), (at.Id, "At title", execution.UtcDateTime) },
            publications.Select(item => (item.PostId, item.Title, item.PublishedTimeUtc)));
        var saved = await db.Post.AsNoTracking().ToDictionaryAsync(post => post.Id, ct);
        foreach (var (id, slug, lastModifiedUtc) in due)
        {
            var post = saved[id];
            Assert.Equal(PostStatus.Published, post.PostStatus);
            Assert.Equal(execution.UtcDateTime, post.PubDateUtc);
            Assert.Equal($"2027/1/1/{slug}", post.RouteLink);
            Assert.Null(post.ScheduledPublishTimeUtc);
            Assert.Equal(lastModifiedUtc, post.LastModifiedUtc);
        }
        Assert.Equal(untouched, ineligible.Select(post => State(saved[post.Id])));
        // The immediately-after-cutoff row must remain ineligible on the second pass as well.
        var repeat = new PublishScheduledPostCommandHandler(db, new SequenceTimeProvider(cutoff, execution), events.Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);
        Assert.Equal(0, await repeat.HandleAsync(new(), ct));
        Assert.Equal(2, notices.Count);
        var savedAfterRepeat = await db.Post.AsNoTracking().ToDictionaryAsync(post => post.Id, ct);
        Assert.Equal(untouched, ineligible.Select(post => State(savedAfterRepeat[post.Id])));
    }

    [Fact]
    public async Task HandleAsync_EmptySelection_DoesNotSaveOrNotify()
    {
        var probe = new ScheduledSaveProbe();
        using var db = ProbeDb(probe);
        db.BlogConfiguration.Add(new BlogConfigurationEntity { CfgKey = "must-not-save", CfgValue = "pending", LastModifiedTimeUtc = DueCutoffUtc.UtcDateTime });
        var events = new Mock<IEventMediator>(MockBehavior.Strict);

        Assert.Equal(0, await ProbeHandler(db, events.Object).HandleAsync(new(), TestContext.Current.CancellationToken));

        Assert.Equal(0, probe.Saves);
        Assert.Empty(events.Invocations);
        Assert.Equal(EntityState.Added, db.ChangeTracker.Entries<BlogConfigurationEntity>().Single().State);
    }

    [Theory]
    [InlineData("save-failure")]
    [InlineData("precommit-cancellation")]
    public async Task HandleAsync_UnsuccessfulSave_DoesNotNotifyOrPersistPublication(string scenario)
    {
        var probe = new ScheduledSaveProbe();
        using var db = ProbeDb(probe);
        var post = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "not-committed", DueCutoffUtc.UtcDateTime);
        db.Post.Add(post);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var original = State(post);
        Exception failure = scenario == "save-failure"
            ? new DbUpdateException("B4 synthetic save failure")
            : new OperationCanceledException("B4 synthetic precommit cancellation");
        probe.Failure = failure;
        var events = new Mock<IEventMediator>(MockBehavior.Strict);

        var actual = await Assert.ThrowsAnyAsync<Exception>(() => ProbeHandler(db, events.Object)
            .HandleAsync(new(), TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.Empty(events.Invocations);
        db.ChangeTracker.Clear();
        Assert.Equal(original, State(await db.Post.SingleAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task HandleAsync_ZeroRowSave_DoesNotNotify()
    {
        var probe = new ScheduledSaveProbe();
        using var db = ProbeDb(probe);
        db.Post.Add(CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "zero-save", DueCutoffUtc.UtcDateTime));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        probe.SuppressSave = true;
        var events = new Mock<IEventMediator>(MockBehavior.Strict);

        Assert.Equal(0, await ProbeHandler(db, events.Object).HandleAsync(new(), TestContext.Current.CancellationToken));
        Assert.Empty(events.Invocations);
        db.ChangeTracker.Clear();
        Assert.Equal(PostStatus.Draft, (await db.Post.SingleAsync(TestContext.Current.CancellationToken)).PostStatus);
    }

    [Fact]
    public async Task HandleAsync_PostCommitCancellation_UsesNoncancelableNotifications()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = new ScheduledSaveProbe();
        using var db = ProbeDb(probe);
        db.Post.Add(CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "committed", DueCutoffUtc.UtcDateTime));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        probe.AfterSave = cancellation.Cancel;
        var notices = new List<IEvent>();
        var events = RecordingEvents(notices);

        Assert.Equal(1, await ProbeHandler(db, events.Object).HandleAsync(new(), cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal([typeof(PostChangedEvent), typeof(ScheduledPostsPublishedEvent)], notices.Select(item => item.GetType()));
        Assert.All(events.Invocations, invocation => Assert.Equal(CancellationToken.None, invocation.Arguments[2]));
        db.ChangeTracker.Clear();
        Assert.Equal(PostStatus.Published, (await db.Post.SingleAsync(TestContext.Current.CancellationToken)).PostStatus);
    }

    [Fact]
    public async Task HandleAsync_CacheSubscriberMutatesPosts_HandsOffDetachedReadOnlySnapshot()
    {
        using var db = CreateDbContext();
        var first = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "first", DueCutoffUtc.UtcDateTime);
        var second = CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "second", DueCutoffUtc.UtcDateTime);
        first.Title = "Captured first";
        second.Title = "Captured second";
        db.Post.AddRange(first, second);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        ScheduledPostsPublishedEvent? captured = null;
        var events = new Mock<IEventMediator>();
        WireEvents(events, (item, token) =>
            {
                Assert.Equal(CancellationToken.None, token);
                if (item is PostChangedEvent)
                {
                    first.Title = "Renamed first";
                    first.PostContent = "Replaced";
                    first.RouteLink = "replaced";
                    first.PubDateUtc = DueCutoffUtc.UtcDateTime.AddDays(20);
                    db.Post.Remove(second);
                }
                else captured = Assert.IsType<ScheduledPostsPublishedEvent>(item);
                return Task.CompletedTask;
            });

        Assert.Equal(2, await ProbeHandler(db, events.Object).HandleAsync(new(), TestContext.Current.CancellationToken));

        Assert.NotNull(captured);
        var expected = new[]
        {
            (first.Id, "Captured first", SuccessfulPublishTimeUtc.UtcDateTime),
            (second.Id, "Captured second", SuccessfulPublishTimeUtc.UtcDateTime)
        };
        Assert.Equal(expected, captured.Posts.Select(post => (post.PostId, post.Title, post.PublishedTimeUtc)));
        Assert.Equal(new PostPublication(first.Id, "2026/8/15/first", "Content", true, first.LastModifiedUtc),
            captured.Posts[0].Publication);
        if (captured.Posts is IList<ScheduledPostPublication> list)
        {
            Assert.True(list.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
            Assert.Throws<NotSupportedException>(() => list[0] = list[0] with { Title = "replacement" });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, captured.Posts.Select(post => (post.PostId, post.Title, post.PublishedTimeUtc)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HandleAsync_NotificationFailures_PreservePublicationAndOriginalCacheException(bool cacheFails, bool handoffFails)
    {
        using var db = CreateDbContext();
        db.Post.Add(CreatePostEntity(Guid.NewGuid(), PostStatus.Draft, "failure-policy", DueCutoffUtc.UtcDateTime));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        const string secret = "B4-PAYLOAD-EXCEPTION-SENTINEL";
        var cacheFailure = new InvalidOperationException(secret);
        var handoffFailure = new OperationCanceledException(secret);
        var calls = new List<Type>();
        var events = new Mock<IEventMediator>();
        WireEvents(events, (item, token) =>
            {
                calls.Add(item.GetType());
                Assert.Equal(CancellationToken.None, token);
                return item switch
                {
                    PostChangedEvent when cacheFails => Task.FromException(cacheFailure),
                    ScheduledPostsPublishedEvent when handoffFails => Task.FromException(handoffFailure),
                    _ => Task.CompletedTask
                };
            });
        var logger = new Mock<ILogger<PublishScheduledPostCommandHandler>>();
        var handler = new PublishScheduledPostCommandHandler(db, new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), events.Object, logger.Object);

        if (cacheFails)
            Assert.Same(cacheFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(new(), TestContext.Current.CancellationToken)));
        else
            Assert.Equal(1, await handler.HandleAsync(new(), TestContext.Current.CancellationToken));

        Assert.Equal([typeof(PostChangedEvent), typeof(ScheduledPostsPublishedEvent)], calls);
        db.ChangeTracker.Clear();
        var post = await db.Post.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(SuccessfulPublishTimeUtc.UtcDateTime, post.PubDateUtc);
        Assert.Equal("2026/8/15/failure-policy", post.RouteLink);
        if (handoffFails)
        {
            var diagnostic = Assert.Single(logger.Invocations, invocation => invocation.Method.Name == "Log");
            Assert.Null(diagnostic.Arguments[3]);
            Assert.DoesNotContain(secret, diagnostic.Arguments[2]!.ToString()!);
            Assert.Contains(nameof(OperationCanceledException), diagnostic.Arguments[2]!.ToString()!);
        }
    }

    private static Mock<IEventMediator> RecordingEvents(List<IEvent> notices)
    {
        var events = new Mock<IEventMediator>();
        WireEvents(events, (item, token) =>
            {
                Assert.Equal(CancellationToken.None, token);
                notices.Add(item);
                return Task.CompletedTask;
            });
        return events;
    }

    private static void WireEvents(Mock<IEventMediator> events, Func<IEvent, CancellationToken, Task> publish)
    {
        events.Setup(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns((PostChangedEvent item, EventMediationSettings _, CancellationToken token) => publish(item, token));
        events.Setup(m => m.PublishAsync(It.IsAny<ScheduledPostsPublishedEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns((ScheduledPostsPublishedEvent item, EventMediationSettings _, CancellationToken token) => publish(item, token));
    }

    private static PublishScheduledPostCommandHandler ProbeHandler(BlogDbContext db, IEventMediator events) =>
        new(db, new SequenceTimeProvider(DueCutoffUtc, SuccessfulPublishTimeUtc), events,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);

    private static BlogDbContext ProbeDb(ScheduledSaveProbe probe) => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(probe).Options);

    private static (Guid Id, string Title, PostStatus Status, bool Deleted, DateTime? Schedule, DateTime? Published, string? Route, DateTime? Modified)
        State(PostEntity post) => (post.Id, post.Title, post.PostStatus, post.IsDeleted, post.ScheduledPublishTimeUtc,
            post.PubDateUtc, post.RouteLink, post.LastModifiedUtc);

    // The two contexts share a SQLite connection. Pause after selection, before the route transaction.
    private sealed class PublicationTransactionProbe(Func<CancellationToken, Task> beforeTransaction) : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            await beforeTransaction(cancellationToken);
            return result;
        }
    }

    private sealed class ScheduledSaveProbe : SaveChangesInterceptor
    {
        public int Saves { get; private set; }
        public Exception? Failure { get; set; }
        public bool SuppressSave { get; set; }
        public Action? AfterSave { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves++;
            if (Failure is not null) throw Failure;
            return ValueTask.FromResult(SuppressSave ? InterceptionResult<int>.SuppressWithResult(0) : result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            AfterSave?.Invoke();
            return ValueTask.FromResult(result);
        }
    }
}
