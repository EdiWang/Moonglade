using LiteBus.Events.Abstractions;
using Microsoft.Data.Sqlite;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moq;

namespace Moonglade.Features.Tests.Post;

public class BulkPostCommandTests
{
    private static PostEntity Published(string slug) => new()
    {
        Id = Guid.NewGuid(),
        Title = slug,
        Slug = slug,
        PostStatus = PostStatus.Published,
        PubDateUtc = DateTime.UtcNow,
        CreateTimeUtc = DateTime.UtcNow,
        RouteLink = $"2026/1/1/{slug}"
    };

    [Fact]
    public async Task BulkLinks_RetriesStalePostWithoutOverwritingNewerContent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var post = Published("original");
        var unrelated = Published("unrelated");
        db.Post.AddRange(post, unrelated);
        db.Tag.Add(new TagEntity { Id = 11, DisplayName = "New", NormalizedName = "new" });
        await db.SaveChangesAsync(ct);

        await using (var editor = new BlogDbContext(options))
        {
            var current = await editor.Post.SingleAsync(p => p.Id == post.Id, ct);
            current.PostContent = "Newer content";
            current.LastModifiedUtc = DateTime.UtcNow;
            current.Tags.Add(new TagEntity { DisplayName = "Other", NormalizedName = "other" });
            await editor.SaveChangesAsync(ct);
        }

        var events = new Mock<IEventMediator>();
        var result = await new BulkPostCommandHandler(db, events.Object)
            .HandleAsync(new BulkPostCommand([post.Id], BulkPostAction.AddTags, [11]), ct);

        Assert.Equal(EntityState.Unchanged, db.Entry(unrelated).State);
        Assert.Equal(post.Id, Assert.Single(result.ChangedIds));
        var saved = await db.Post.AsNoTracking().Include(p => p.Tags).SingleAsync(p => p.Id == post.Id, ct);
        Assert.Equal("Newer content", saved.PostContent);
        Assert.Equal(["New", "Other"], saved.Tags.Select(t => t.DisplayName).Order());
        events.Verify(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), default, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task BulkLinks_DatabaseFailure_IsNotRetried()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var post = Published("original");
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);

        var attempts = 0;
        db.SavingChanges += (_, _) =>
        {
            attempts++;
            throw new DbUpdateException("Write failed");
        };
        var events = new Mock<IEventMediator>();
        var handler = new BulkPostCommandHandler(db, events.Object);
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            handler.HandleAsync(new BulkPostCommand([post.Id], BulkPostAction.Recycle), ct));
        Assert.Equal(1, attempts);
        events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task BulkLinks_OnlyChangesRequestedRelationshipsAndInvalidatesOncePerWrite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var events = new Mock<IEventMediator>();
        var handler = new BulkPostCommandHandler(db, events.Object);
        var post = Published("test");
        var other = Published("another");
        post.Tags.Add(new TagEntity { Id = 10, DisplayName = "Keep", NormalizedName = "keep" });
        post.PostCategory.Add(new PostCategoryEntity { Category = new CategoryEntity { Id = 101, DisplayName = "Keep", Slug = "keep" } });
        db.Post.AddRange(post, other);
        db.Tag.Add(new TagEntity { Id = 11, DisplayName = "New", NormalizedName = "new" });
        db.Category.Add(new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud" });
        await db.SaveChangesAsync(ct);
        Guid[] ids = [post.Id, other.Id];
        foreach (var action in new[] { BulkPostAction.AddTags, BulkPostAction.AddCategories,
                     BulkPostAction.RemoveTags, BulkPostAction.RemoveCategories })
        {
            var target = action is BulkPostAction.AddTags or BulkPostAction.RemoveTags ? 11 : 100;
            var command = new BulkPostCommand(ids, action, [target, target]);
            Assert.Equal(2, (await handler.HandleAsync(command, ct)).ChangedIds.Length);
            Assert.Empty((await handler.HandleAsync(command, ct)).ChangedIds);
        }
        db.ChangeTracker.Clear();
        var saved = await db.Post.Include(p => p.Tags).Include(p => p.PostCategory).SingleAsync(p => p.Id == post.Id, ct);
        Assert.Equal(10, Assert.Single(saved.Tags).Id);
        Assert.Equal(101, Assert.Single(saved.PostCategory).CategoryId);
        Assert.Equal(post.PubDateUtc, saved.PubDateUtc);
        Assert.Equal(post.RouteLink, saved.RouteLink);
        events.Verify(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), default, CancellationToken.None), Times.Exactly(4));

        var actor = Guid.NewGuid();
        var recycle = new BulkPostCommand(ids, BulkPostAction.Recycle) { ActorId = actor };
        Assert.Equal(2, (await handler.HandleAsync(recycle, ct)).ChangedIds.Length);
        var deleted = await db.Post.AsNoTracking().Where(p => p.IsDeleted).ToListAsync(ct);
        Assert.Equal(2, deleted.Count);
        Assert.All(deleted, p => Assert.Equal(actor, p.DeletedByAccountId));
        Assert.NotNull(Assert.Single(deleted.Select(p => p.DeletedAtUtc).Distinct()));
    }
}
