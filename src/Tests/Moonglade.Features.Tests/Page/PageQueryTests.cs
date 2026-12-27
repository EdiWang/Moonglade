using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Page;

namespace Moonglade.Features.Tests.Page;

public class PageQueryTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task GetPageBySlugQuery_ReturnsOnlyPublishedNonDeletedPage()
    {
        using var db = CreateDbContext();
        db.BlogPage.AddRange(
            CreatePageEntity(Guid.NewGuid(), "active-page"),
            CreatePageEntity(Guid.NewGuid(), "deleted-page", isDeleted: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        db.BlogPage.Add(CreatePageEntity(Guid.NewGuid(), "draft-page", isPublished: false));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var handler = new GetPageBySlugQueryHandler(db);

        var active = await handler.HandleAsync(new GetPageBySlugQuery("active-page"), TestContext.Current.CancellationToken);
        var deleted = await handler.HandleAsync(new GetPageBySlugQuery("deleted-page"), TestContext.Current.CancellationToken);

        Assert.NotNull(active);
        Assert.Equal("active-page", active.Slug);
        Assert.Null(deleted);
        Assert.Null(await handler.HandleAsync(new GetPageBySlugQuery("draft-page"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ListPageSegmentsQuery_DefaultReturnsOnlyNotDeletedPages()
    {
        using var db = CreateDbContext();
        db.BlogPage.AddRange(
            CreatePageEntity(Guid.NewGuid(), "active-page"),
            CreatePageEntity(Guid.NewGuid(), "deleted-page", isDeleted: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPageSegmentsQueryHandler(db);

        var result = await handler.HandleAsync(new ListPageSegmentsQuery(), TestContext.Current.CancellationToken);

        Assert.Single(result);
        Assert.Equal("active-page", result[0].Slug);
        Assert.False(result[0].IsDeleted);
    }

    [Fact]
    public async Task ListPageSegmentsQuery_DeletedOnlyReturnsDeletedPages()
    {
        using var db = CreateDbContext();
        db.BlogPage.AddRange(
            CreatePageEntity(Guid.NewGuid(), "active-page"),
            CreatePageEntity(Guid.NewGuid(), "deleted-page", isDeleted: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new ListPageSegmentsQueryHandler(db);

        var result = await handler.HandleAsync(new ListPageSegmentsQuery(DeletedOnly: true), TestContext.Current.CancellationToken);

        Assert.Single(result);
        Assert.Equal("deleted-page", result[0].Slug);
        Assert.True(result[0].IsDeleted);
    }

    [Fact]
    public async Task GetStyleSheetQuery_PublicRequiresPublishedActiveOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateSqliteContext();
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var published = CreatePageEntity(Guid.NewGuid(), "published");
        var legacy = CreatePageEntity(Guid.NewGuid(), "legacy");
        var draft = CreatePageEntity(Guid.NewGuid(), "draft", isPublished: false);
        var recycled = CreatePageEntity(Guid.NewGuid(), "recycled", isDeleted: true);
        var publishedId = AddStyleSheet(db, published);
        var legacyId = AddStyleSheet(db, legacy, uppercase: true);
        var draftId = AddStyleSheet(db, draft);
        var recycledId = AddStyleSheet(db, recycled);
        var orphanId = AddStyleSheet(db, CreatePageEntity(Guid.NewGuid(), "orphan"));
        var missing = CreatePageEntity(Guid.NewGuid(), "missing");
        missing.CssId = Guid.NewGuid().ToString();
        db.BlogPage.AddRange(published, legacy, draft, recycled, missing);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var handler = new GetStyleSheetQueryHandler(db);
        Assert.Equal(".published {}", (await handler.HandleAsync(new GetStyleSheetQuery(publishedId), ct))?.CssContent);
        Assert.Equal(".legacy {}", (await handler.HandleAsync(new GetStyleSheetQuery(legacyId), ct))?.CssContent);
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(draftId), ct));
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(recycledId), ct));
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(orphanId), ct));
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(Guid.Parse(missing.CssId)), ct));
    }

    [Fact]
    public async Task GetStyleSheetQuery_EditorRequiresMatchingActiveOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateSqliteContext();
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var published = CreatePageEntity(Guid.NewGuid(), "published");
        var draft = CreatePageEntity(Guid.NewGuid(), "draft", isPublished: false);
        var recycled = CreatePageEntity(Guid.NewGuid(), "recycled", isDeleted: true);
        var publishedId = AddStyleSheet(db, published);
        var draftId = AddStyleSheet(db, draft, uppercase: true);
        var recycledId = AddStyleSheet(db, recycled);
        db.BlogPage.AddRange(published, draft, recycled);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var handler = new GetStyleSheetQueryHandler(db);
        Assert.Equal(".draft {}", (await handler.HandleAsync(new GetStyleSheetQuery(draftId, draft.Id), ct))?.CssContent);
        Assert.Equal(".published {}", (await handler.HandleAsync(new GetStyleSheetQuery(publishedId, published.Id), ct))?.CssContent);
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(draftId, published.Id), ct));
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(publishedId, draft.Id), ct));
        Assert.Null(await handler.HandleAsync(new GetStyleSheetQuery(recycledId, recycled.Id), ct));
    }

    private static BlogDbContext CreateSqliteContext() =>
        new(new DbContextOptionsBuilder<BlogDbContext>().UseSqlite("Data Source=:memory:").Options);

    private static Guid AddStyleSheet(BlogDbContext db, PageEntity page, bool uppercase = false)
    {
        var id = uppercase ? Guid.Parse("abcdef01-2345-4678-9abc-def012345678") : Guid.NewGuid();
        page.CssId = uppercase ? id.ToString().ToUpperInvariant() : id.ToString();
        db.StyleSheet.Add(new StyleSheetEntity
        {
            Id = id,
            FriendlyName = $"page_{page.Slug}",
            CssContent = $".{page.Slug} {{}}",
            LastModifiedTimeUtc = page.CreateTimeUtc
        });
        return id;
    }

    private static PageEntity CreatePageEntity(Guid id, string slug, bool isDeleted = false, bool isPublished = true)
    {
        return new PageEntity
        {
            Id = id,
            Title = slug,
            Slug = slug,
            MetaDescription = "Meta description",
            HtmlContent = "<p>Hello</p>",
            CssId = string.Empty,
            HideSidebar = false,
            IsPublished = isPublished,
            IsDeleted = isDeleted,
            CreateTimeUtc = DateTime.UtcNow.AddDays(-1),
            UpdateTimeUtc = DateTime.UtcNow.AddDays(-1)
        };
    }
}
