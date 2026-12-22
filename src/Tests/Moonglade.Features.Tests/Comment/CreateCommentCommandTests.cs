using Microsoft.Extensions.Logging;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Features.Comment;
using Moq;

namespace Moonglade.Features.Tests.Comment;

public class CreateCommentCommandTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_PostDoesNotExist_ReturnsNullAndDoesNotCreateComment()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var request = CreateCommentRequest();

        var result = await handler.HandleAsync(CreateCommand(Guid.NewGuid(), request, closeAfterDays: 30), TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Empty(await db.Comment.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(PostStatus.Draft, false, true)]
    [InlineData(PostStatus.Published, true, true)]
    [InlineData(PostStatus.Published, false, false)]
    public async Task HandleAsync_IneligiblePost_ReturnsNullAndDoesNotCreateComment(
        PostStatus status, bool deleted, bool commentEnabled)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var postId = await SeedPostAsync(db, DateTime.UtcNow, status, deleted, commentEnabled);

        var result = await CreateHandler(db).HandleAsync(CreateCommand(postId, CreateCommentRequest()), ct);

        Assert.Null(result);
        Assert.Empty(await db.Comment.ToListAsync(ct));
    }

    [Fact]
    public async Task HandleAsync_NullPayload_ThrowsBeforeSaving()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = CreateCommand(Guid.NewGuid(), null!);

        await Assert.ThrowsAsync<ArgumentNullException>(nameof(command.Payload),
            () => handler.HandleAsync(command, TestContext.Current.CancellationToken));

        Assert.Empty(await db.Comment.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task HandleAsync_ValidPayload_CreatesCommentWithApprovalFromConfiguration(bool requireReview, bool expectedApproved)
    {
        using var db = CreateDbContext();
        var postId = await SeedPostAsync(db, DateTime.UtcNow);
        var handler = CreateHandler(db);
        var request = CreateCommentRequest();

        var result = await handler.HandleAsync(CreateCommand(postId, request, requireReview), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(request.Username, result.Username);
        Assert.Equal(request.Content, result.CommentContent);
        Assert.Equal(request.Email, result.Email);
        Assert.Equal("127.0.0.1", result.IpAddress);
        Assert.Equal("Test Post", result.PostTitle);
        Assert.Equal(expectedApproved, result.IsApproved);

        var comment = await db.Comment.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expectedApproved, comment.IsApproved);
    }

    [Fact]
    public async Task HandleAsync_PostOlderThanCloseCommentAfterDays_ReturnsNullAndDoesNotCreateComment()
    {
        using var db = CreateDbContext();
        var postId = await SeedPostAsync(db, DateTime.UtcNow.AddDays(-10));
        var handler = CreateHandler(db);

        var result = await handler.HandleAsync(CreateCommand(postId, CreateCommentRequest(), closeAfterDays: 3), TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Empty(await db.Comment.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_PostWithinCloseCommentAfterDays_CreatesComment()
    {
        using var db = CreateDbContext();
        var postId = await SeedPostAsync(db, DateTime.UtcNow.AddDays(-1));
        var handler = CreateHandler(db);

        var result = await handler.HandleAsync(CreateCommand(postId, CreateCommentRequest(), closeAfterDays: 3), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Single(await db.Comment.ToListAsync(TestContext.Current.CancellationToken));
    }

    private static CreateCommentCommandHandler CreateHandler(BlogDbContext db) =>
        new(Mock.Of<ILogger<CreateCommentCommandHandler>>(), db);

    private static CreateCommentCommand CreateCommand(Guid postId, CommentRequest payload,
        bool requireReview = false, int closeAfterDays = 0) =>
        new(postId, payload, "127.0.0.1", new BlogSettingsSnapshot
        {
            CommentSettings = new CommentSettings
            {
                CloseCommentAfterDays = closeAfterDays,
                RequireCommentReview = requireReview
            }
        });

    private static async Task<Guid> SeedPostAsync(BlogDbContext db, DateTime pubDateUtc,
        PostStatus status = PostStatus.Published, bool deleted = false, bool commentEnabled = true)
    {
        var postId = Guid.NewGuid();
        db.Post.Add(new Data.Entities.PostEntity
        {
            Id = postId,
            Title = "Test Post",
            CreateTimeUtc = pubDateUtc,
            PubDateUtc = pubDateUtc,
            PostStatus = status,
            IsDeleted = deleted,
            CommentEnabled = commentEnabled
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return postId;
    }

    private static CommentRequest CreateCommentRequest()
    {
        return new CommentRequest
        {
            Username = "Reader",
            Content = "Nice post",
            Email = "reader@example.com"
        };
    }
}
