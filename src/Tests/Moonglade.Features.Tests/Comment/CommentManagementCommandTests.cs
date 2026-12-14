using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Moonglade.ActivityLog;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Comment;
using Moq;
using System.Data.Common;

namespace Moonglade.Features.Tests.Comment;

public class CommentManagementCommandTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplyCommentCommand_CreatesReplyAndReturnsCommentReply(bool enableLinks)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        await using var db = CreateRelationalDbContext(connection);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.Add(CreateCommentEntity(commentId, postId, isApproved: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var snapshot = new BlogSettingsSnapshot
        {
            CommentSettings = new CommentSettings { EnableMarkdownLinks = enableLinks }
        };
        var handler = new ReplyCommentCommandHandler(Mock.Of<ILogger<ReplyCommentCommandHandler>>(), db);

        const string markdown = "**Thanks** [example](https://example.com)";
        var result = await handler.HandleAsync(new ReplyCommentCommand(commentId, markdown, snapshot), ct);
        Assert.Equal(ReplyCommentOutcome.Saved, result.Outcome);
        var saved = Assert.IsType<Moonglade.Data.DTO.CommentReply>(result.Reply);

        Assert.Equal(commentId, saved.CommentId);
        Assert.Equal(postId, saved.PostId);
        Assert.Equal(markdown, saved.ReplyContent);
        Assert.Contains("<strong>Thanks</strong>", saved.ReplyContentHtml);
        if (enableLinks)
        {
            Assert.Contains("<a href=\"https://example.com\"", saved.ReplyContentHtml);
        }
        else
        {
            Assert.Contains("[example](https://example.com)", saved.ReplyContentHtml);
            Assert.DoesNotContain("<a", saved.ReplyContentHtml);
        }
        Assert.Equal("Test Post", saved.Title);
        Assert.Equal("2024/1/1/test-post", saved.RouteLink);
        Assert.Equal("reader@example.com", saved.Email);
        Assert.Equal("Nice post", saved.CommentContent);

        var reply = await db.CommentReply.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(commentId, reply.CommentId);
        Assert.Equal(markdown, reply.ReplyContent);
    }

    [Fact]
    public async Task ReplyCommentCommand_RequiresApprovalAndReplaysOnlyTheSameReply()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        await using var db = CreateRelationalDbContext(connection);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var handler = new ReplyCommentCommandHandler(Mock.Of<ILogger<ReplyCommentCommandHandler>>(), db);
        var command = new ReplyCommentCommand(commentId, "Reply", new(), Guid.NewGuid());

        Assert.Equal(ReplyCommentOutcome.NotFound, (await handler.HandleAsync(command, ct)).Outcome);
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.AddRange(CreateCommentEntity(commentId, postId, false), CreateCommentEntity(otherId, postId, true));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        Assert.Equal(ReplyCommentOutcome.NotApproved, (await handler.HandleAsync(command, ct)).Outcome);
        Assert.False(await db.CommentReply.AnyAsync(ct));

        var approval = new SetCommentApprovalCommandHandler(db);
        await approval.HandleAsync(Approval(commentId, true), ct);
        var saved = await handler.HandleAsync(command, ct);
        Assert.Equal(ReplyCommentOutcome.Saved, saved.Outcome);
        Assert.Equal(command.ReplyId, saved.Reply!.Id);
        Assert.Equal(saved.Reply, (await handler.HandleAsync(command, ct)).Reply);
        Assert.Equal(ReplyCommentOutcome.ReplyIdConflict, (await handler.HandleAsync(command with { ReplyContent = "Edited" }, ct)).Outcome);
        Assert.Equal(ReplyCommentOutcome.ReplyIdConflict, (await handler.HandleAsync(command with { CommentId = otherId }, ct)).Outcome);

        await approval.HandleAsync(Approval(commentId, false), ct);
        var replay = await handler.HandleAsync(command, ct);
        Assert.Equal(ReplyCommentOutcome.AlreadySaved, replay.Outcome);
        Assert.Equal(saved.Reply, replay.Reply);
        Assert.Equal(ReplyCommentOutcome.NotApproved, (await handler.HandleAsync(command with { ReplyId = Guid.NewGuid() }, ct)).Outcome);
        Assert.Single(await db.CommentReply.ToListAsync(ct));
    }

    private static BlogDbContext CreateRelationalDbContext(SqliteConnection connection, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite(connection, options => options.ExecutionStrategy(dependencies => new RetryTimeoutStrategy(dependencies)))
            .AddInterceptors(interceptors).Options);

    private static SetCommentApprovalCommand Approval(Guid id, bool approved) =>
        new(id, approved, new CreateActivityLogCommand(
            ActivityEvents.CommentApprovalToggled, ActivityActorKind.Administrator, "Moderator", TargetId: id.ToString(),
            Details: ActivityLogDetails.Create(("CommentId", id))));

    [Fact]
    public async Task ToggleApprovalCommand_TogglesMatchingComments()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var untouchedId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.AddRange(
            CreateCommentEntity(firstId, postId, isApproved: true),
            CreateCommentEntity(secondId, postId, isApproved: false),
            CreateCommentEntity(untouchedId, postId, isApproved: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ToggleApprovalCommandHandler(db, Mock.Of<ILogger<ToggleApprovalCommandHandler>>());

        await handler.HandleAsync(new ToggleApprovalCommand([firstId, secondId]), TestContext.Current.CancellationToken);

        Assert.False((await db.Comment.FindAsync([firstId], TestContext.Current.CancellationToken))!.IsApproved);
        Assert.True((await db.Comment.FindAsync([secondId], TestContext.Current.CancellationToken))!.IsApproved);
        Assert.True((await db.Comment.FindAsync([untouchedId], TestContext.Current.CancellationToken))!.IsApproved);
    }

    [Fact]
    public async Task ToggleApprovalCommand_EmptyIds_DoesNotModifyComments()
    {
        using var db = CreateDbContext();
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.Add(CreateCommentEntity(commentId, postId, isApproved: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ToggleApprovalCommandHandler(db, Mock.Of<ILogger<ToggleApprovalCommandHandler>>());

        await handler.HandleAsync(new ToggleApprovalCommand([]), TestContext.Current.CancellationToken);

        Assert.True((await db.Comment.FindAsync([commentId], TestContext.Current.CancellationToken))!.IsApproved);
    }

    [Fact]
    public async Task SetApproval_ReportsTransitionsAndPreservesRepliesWhenUnpublished()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var comment = CreateCommentEntity(commentId, postId, isApproved: false);
        comment.Replies.Add(new CommentReplyEntity
        {
            Id = Guid.NewGuid(),
            CommentId = commentId,
            ReplyContent = "Historical reply",
            CreateTimeUtc = DateTime.UtcNow
        });
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.Add(comment);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var set = new SetCommentApprovalCommandHandler(db);
        var publicComments = new GetApprovedCommentsQueryHandler(db);
        Assert.Equal(CommentApprovalOutcome.Changed, await set.HandleAsync(Approval(commentId, true), ct));
        Assert.Equal(CommentApprovalOutcome.Unchanged, await set.HandleAsync(Approval(commentId, true), ct));
        var published = Assert.Single(await publicComments.HandleAsync(new GetApprovedCommentsQuery(postId), ct));
        Assert.Equal("Historical reply", Assert.Single(published.Replies).ReplyContent);

        Assert.Equal(CommentApprovalOutcome.Changed, await set.HandleAsync(Approval(commentId, false), ct));
        Assert.Equal(CommentApprovalOutcome.Unchanged, await set.HandleAsync(Approval(commentId, false), ct));
        Assert.Equal(CommentApprovalOutcome.NotFound, await set.HandleAsync(Approval(Guid.NewGuid(), true), ct));
        Assert.Empty(await publicComments.HandleAsync(new GetApprovedCommentsQuery(postId), ct));
        Assert.Equal(commentId, (await db.CommentReply.SingleAsync(ct)).CommentId);
        Assert.Equal(2, await db.ActivityLog.CountAsync(ct));
    }

    [Fact]
    public async Task SetApproval_WithLostCommitAcknowledgement_ReturnsChangedAndRecordsOneActivity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var lostCommit = new LostCommitAcknowledgement();
        await using var db = CreateRelationalDbContext(connection, lostCommit);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.Add(CreateCommentEntity(commentId, postId, isApproved: false));
        await db.SaveChangesAsync(ct);

        lostCommit.Armed = true;
        var command = Approval(commentId, true);
        var handler = new SetCommentApprovalCommandHandler(db);
        Assert.Equal(CommentApprovalOutcome.Changed, await handler.HandleAsync(command, ct));
        Assert.False(lostCommit.Armed);
        Assert.True((await db.Comment.AsNoTracking().SingleAsync(ct)).IsApproved);
        Assert.Equal(CommentApprovalOutcome.Unchanged, await handler.HandleAsync(command, ct));
        var activity = await db.ActivityLog.SingleAsync(ct);
        Assert.Equal(ActivityEvents.CommentApprovalToggled, activity.EventKey);
        Assert.Equal(commentId.ToString(), activity.TargetId);
    }

    [Fact]
    public async Task SetApproval_WhenActivityCannotBeWritten_RollsBackTheApproval()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        await using var db = CreateRelationalDbContext(connection);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.Add(CreateCommentEntity(commentId, postId, isApproved: true));
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER reject_activity BEFORE INSERT ON ActivityLog BEGIN SELECT RAISE(ABORT, 'Insert rejected'); END;", ct);

        var handler = new SetCommentApprovalCommandHandler(db);
        await Assert.ThrowsAsync<DbUpdateException>(() => handler.HandleAsync(Approval(commentId, false), ct));
        Assert.True((await db.Comment.AsNoTracking().SingleAsync(ct)).IsApproved);
        Assert.False(await db.ActivityLog.AnyAsync(ct));
    }

    private sealed class RetryTimeoutStrategy(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, 1, TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is TimeoutException;
    }

    private sealed class LostCommitAcknowledgement : DbTransactionInterceptor
    {
        public bool Armed { get; set; }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!Armed) return Task.CompletedTask;
            Armed = false;
            throw new TimeoutException("Commit acknowledgement lost");
        }
    }

    [Fact]
    public async Task DeleteCommentsCommand_RemovesMatchingCommentsAndReplies()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        var postId = Guid.NewGuid();
        var deleteId = Guid.NewGuid();
        var keepId = Guid.NewGuid();
        var deleteComment = CreateCommentEntity(deleteId, postId, isApproved: true);
        var keepComment = CreateCommentEntity(keepId, postId, isApproved: true);
        deleteComment.Replies.Add(new CommentReplyEntity
        {
            Id = Guid.NewGuid(),
            CommentId = deleteId,
            ReplyContent = "Reply",
            CreateTimeUtc = DateTime.UtcNow
        });
        keepComment.Replies.Add(new CommentReplyEntity
        {
            Id = Guid.NewGuid(),
            CommentId = keepId,
            ReplyContent = "Keep reply",
            CreateTimeUtc = DateTime.UtcNow
        });
        db.Post.Add(CreatePostEntity(postId));
        db.Comment.AddRange(deleteComment, keepComment);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeleteCommentsCommandHandler(db, Mock.Of<ILogger<DeleteCommentsCommandHandler>>());

        await handler.HandleAsync(new DeleteCommentsCommand([deleteId]), TestContext.Current.CancellationToken);

        Assert.Null(await db.Comment.FindAsync([deleteId], TestContext.Current.CancellationToken));
        Assert.NotNull(await db.Comment.FindAsync([keepId], TestContext.Current.CancellationToken));
        Assert.Equal(keepId, (await db.CommentReply.SingleAsync(TestContext.Current.CancellationToken)).CommentId);

        await db.Comment.Where(c => c.Id == keepId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await db.CommentReply.ToListAsync(TestContext.Current.CancellationToken));
    }

    private static PostEntity CreatePostEntity(Guid id)
    {
        return new PostEntity
        {
            Id = id,
            Title = "Test Post",
            Slug = "test-post",
            RouteLink = "2024/1/1/test-post",
            PostStatus = PostStatus.Published,
            CreateTimeUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PubDateUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PostContent = "Content",
            ContentAbstract = "Abstract",
            ContentLanguageCode = "en-us",
            ContentType = "html"
        };
    }

    private static CommentEntity CreateCommentEntity(Guid id, Guid postId, bool isApproved)
    {
        return new CommentEntity
        {
            Id = id,
            PostId = postId,
            Username = "Reader",
            Email = "reader@example.com",
            IPAddress = "127.0.0.1",
            CommentContent = "Nice post",
            CreateTimeUtc = DateTime.UtcNow,
            IsApproved = isApproved
        };
    }
}
