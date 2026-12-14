using LiteBus.Events.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Page;
using Moq;

namespace Moonglade.Features.Tests.Page;

public class PageCommandTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task CreatePageCommand_WithoutCss_DoesNotCreateStyleSheet()
    {
        using var db = CreateDbContext();
        var handler = new CreatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<CreatePageCommandHandler>>());
        var request = CreateEditPageRequest();
        request.CssContent = string.Empty;
        var before = DateTime.UtcNow;

        var pageId = await handler.HandleAsync(new CreatePageCommand(request), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        var page = await db.BlogPage.SingleAsync(p => p.Id == pageId, TestContext.Current.CancellationToken);
        Assert.Equal("test-page", page.Slug);
        Assert.Equal("Test Page", page.Title);
        Assert.Equal(string.Empty, page.CssId);
        Assert.Empty(await db.StyleSheet.ToListAsync(TestContext.Current.CancellationToken));
        Assert.InRange(page.CreateTimeUtc, before, after);
        Assert.InRange(page.UpdateTimeUtc!.Value, before, after);
    }

    [Fact]
    public async Task CreatePageCommand_WithCss_StoresPageAndStyleSheet()
    {
        using var db = CreateDbContext();
        var handler = new CreatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<CreatePageCommandHandler>>());
        var request = CreateEditPageRequest();
        request.Slug = "  Mixed-Slug  ";
        request.CssContent = "body { color: red; }";

        var pageId = await handler.HandleAsync(new CreatePageCommand(request), TestContext.Current.CancellationToken);

        var page = await db.BlogPage.SingleAsync(p => p.Id == pageId, TestContext.Current.CancellationToken);
        var styleSheet = await db.StyleSheet.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("mixed-slug", page.Slug);
        Assert.Equal(styleSheet.Id.ToString(), page.CssId);
        Assert.Equal("body { color: red; }", styleSheet.CssContent);
    }

    [Fact]
    public async Task DuplicatePage_CreatesIndependentUnpublishedCopies()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var source = CreatePageEntity(Guid.NewGuid());
        source.IsPublished = true;
        source.Slug = new string('a', 128);
        var css = CreateStyleSheet(source);
        db.BlogPage.Add(source);
        db.StyleSheet.Add(css);
        await db.SaveChangesAsync(ct);
        var handler = new DuplicatePageCommandHandler(db, Mock.Of<IEventMediator>());

        var first = await handler.HandleAsync(new DuplicatePageCommand(source.Id), ct);
        var second = await handler.HandleAsync(new DuplicatePageCommand(source.Id), ct);

        db.ChangeTracker.Clear();
        var saved = await db.BlogPage.SingleAsync(p => p.Id == first.Id, ct);
        Assert.True((await db.BlogPage.SingleAsync(p => p.Id == source.Id, ct)).IsPublished);
        Assert.False(saved.IsPublished);
        Assert.NotEqual(source.Slug, saved.Slug);
        Assert.NotEqual(second.Slug, saved.Slug);
        Assert.Matches("^[a-z0-9][a-z0-9-]{0,127}$", saved.Slug);
        Assert.Equal(source.HtmlContent, saved.HtmlContent);
        Assert.Equal(source.MetaDescription, saved.MetaDescription);
        Assert.Equal(source.HideSidebar, saved.HideSidebar);
        Assert.NotEqual(source.CssId, saved.CssId);
        var style = await db.StyleSheet.SingleAsync(s => s.Id == Guid.Parse(saved.CssId), ct);
        Assert.Equal(css.CssContent, style.CssContent);
        Assert.True(style.FriendlyName.Length <= 32);
    }

    [Fact]
    public async Task DuplicatePage_SkipsDeletedSource()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var source = CreatePageEntity(Guid.NewGuid());
        source.IsDeleted = true;
        db.BlogPage.Add(source);
        await db.SaveChangesAsync(ct);
        var handler = new DuplicatePageCommandHandler(db, new Mock<IEventMediator>(MockBehavior.Strict).Object);

        Assert.Null(await handler.HandleAsync(new DuplicatePageCommand(source.Id), ct));
        Assert.Single(await db.BlogPage.ToListAsync(ct));
    }

    [Fact]
    public async Task UpdatePageCommand_UpdatesExistingPageFields()
    {
        using var db = CreateDbContext();
        var pageId = Guid.NewGuid();
        var page = CreatePageEntity(pageId);
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new UpdatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<UpdatePageCommandHandler>>());
        var request = CreateEditPageRequest();
        request.Title = " Updated Page ";
        request.Slug = "  Updated-Slug  ";
        request.CssContent = string.Empty;
        var before = DateTime.UtcNow;

        var result = await handler.HandleAsync(new UpdatePageCommand(pageId, request), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        Assert.Equal(pageId, result);
        var saved = await db.BlogPage.SingleAsync(p => p.Id == pageId, TestContext.Current.CancellationToken);
        Assert.Empty(await db.StyleSheet.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Updated Page", saved.Title);
        Assert.Equal("updated-slug", saved.Slug);
        Assert.Equal(request.MetaDescription, saved.MetaDescription);
        Assert.Equal(request.RawHtmlContent, saved.HtmlContent);
        Assert.Equal(request.HideSidebar, saved.HideSidebar);
        Assert.Equal(request.IsPublished, saved.IsPublished);
        Assert.Equal(string.Empty, saved.CssId);
        Assert.InRange(saved.UpdateTimeUtc!.Value, before, after);
    }

    [Fact]
    public async Task UpdatePageCommand_WithCss_ReusesLegacyStyleSheetId()
    {
        using var db = CreateDbContext();
        var pageId = Guid.NewGuid();
        var page = CreatePageEntity(pageId);
        var legacyCssId = Guid.Parse(page.CssId);
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new UpdatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<UpdatePageCommandHandler>>());
        var request = CreateEditPageRequest();
        request.CssContent = "body { color: blue; }";

        await handler.HandleAsync(new UpdatePageCommand(pageId, request), TestContext.Current.CancellationToken);

        var saved = await db.BlogPage.SingleAsync(p => p.Id == pageId, TestContext.Current.CancellationToken);
        var styleSheet = await db.StyleSheet.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(legacyCssId, styleSheet.Id);
        Assert.Equal(legacyCssId.ToString(), saved.CssId);
        Assert.Equal(request.CssContent, styleSheet.CssContent);
    }

    [Fact]
    public async Task UpdatePageCommand_PageDoesNotExist_ThrowsInvalidOperationException()
    {
        using var db = CreateDbContext();
        var handler = new UpdatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<UpdatePageCommandHandler>>());
        var pageId = Guid.NewGuid();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(new UpdatePageCommand(pageId, CreateEditPageRequest()), TestContext.Current.CancellationToken));

        Assert.Contains(pageId.ToString(), exception.Message);
    }

    [Fact]
    public async Task DeletePageCommand_SoftDelete_SetsIsDeleted()
    {
        using var db = CreateDbContext();
        var pageId = Guid.NewGuid();
        var page = CreatePageEntity(pageId);
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeletePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<DeletePageCommandHandler>>());

        var result = await handler.HandleAsync(new DeletePageCommand(pageId, SoftDelete: true), TestContext.Current.CancellationToken);

        Assert.Equal(OperationCode.Done, result);
        Assert.True((await db.BlogPage.SingleAsync(TestContext.Current.CancellationToken)).IsDeleted);
        Assert.NotNull(await db.StyleSheet.FindAsync([Guid.Parse(page.CssId)], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeletePageCommand_HardDelete_RemovesPageAndStyleSheet()
    {
        using var db = CreateDbContext();
        var pageId = Guid.NewGuid();
        var page = CreatePageEntity(pageId);
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeletePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<DeletePageCommandHandler>>());

        var result = await handler.HandleAsync(new DeletePageCommand(pageId), TestContext.Current.CancellationToken);

        Assert.Equal(OperationCode.Done, result);
        Assert.Empty(await db.BlogPage.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await db.StyleSheet.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestorePageCommand_SetsIsDeletedFalse()
    {
        using var db = CreateDbContext();
        var pageId = Guid.NewGuid();
        var page = CreatePageEntity(pageId);
        page.IsDeleted = true;
        db.BlogPage.Add(page);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new RestorePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<RestorePageCommandHandler>>());

        await handler.HandleAsync(new RestorePageCommand(pageId), TestContext.Current.CancellationToken);

        var restoredPage = await db.BlogPage.SingleAsync(p => p.Id == pageId, TestContext.Current.CancellationToken);
        Assert.False(restoredPage.IsDeleted);
    }

    [Fact]
    public async Task EmptyPageRecycleBinCommand_DeletesOnlyDeletedPagesAndReturnsDeletedSlugs()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        var deletedPage = CreatePageEntity(Guid.NewGuid());
        deletedPage.Slug = "deleted-page";
        deletedPage.IsDeleted = true;
        var activePage = CreatePageEntity(Guid.NewGuid());
        activePage.Slug = "active-page";
        db.BlogPage.AddRange(deletedPage, activePage);
        db.StyleSheet.AddRange(CreateStyleSheet(deletedPage), CreateStyleSheet(activePage));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new EmptyPageRecycleBinCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<EmptyPageRecycleBinCommandHandler>>());

        var result = await handler.HandleAsync(new EmptyPageRecycleBinCommand(), TestContext.Current.CancellationToken);

        Assert.Equal(["deleted-page"], result);
        var remainingPage = await db.BlogPage.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(activePage.Id, remainingPage.Id);
        var remainingStyleSheet = await db.StyleSheet.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(Guid.Parse(activePage.CssId), remainingStyleSheet.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageWriteFailure_PreservesPageAndStyleSheet(bool emptyRecycleBin)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var page = CreatePageEntity(Guid.NewGuid());
        page.IsDeleted = emptyRecycleBin;
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_page_update BEFORE UPDATE ON BlogPage
            BEGIN SELECT RAISE(ABORT, 'Rejected page update'); END;
            CREATE TRIGGER reject_page_delete BEFORE DELETE ON BlogPage
            BEGIN SELECT RAISE(ABORT, 'Rejected page delete'); END;
            """, ct);
        var events = new Mock<IEventMediator>(MockBehavior.Strict);

        if (emptyRecycleBin)
        {
            var handler = new EmptyPageRecycleBinCommandHandler(db, events.Object, Mock.Of<ILogger<EmptyPageRecycleBinCommandHandler>>());
            await Assert.ThrowsAsync<DbUpdateException>(() => handler.HandleAsync(new EmptyPageRecycleBinCommand(), ct));
        }
        else
        {
            var handler = new UpdatePageCommandHandler(db, events.Object, Mock.Of<ILogger<UpdatePageCommandHandler>>());
            var request = CreateEditPageRequest();
            request.CssContent = "body { color: blue; }";
            await Assert.ThrowsAsync<DbUpdateException>(() => handler.HandleAsync(new UpdatePageCommand(page.Id, request), ct));
        }

        db.ChangeTracker.Clear();
        var persistedPage = await db.BlogPage.SingleAsync(ct);
        var persistedStyle = await db.StyleSheet.SingleAsync(ct);
        Assert.Equal(page.Title, persistedPage.Title);
        Assert.Equal(page.CssId, persistedPage.CssId);
        Assert.Equal(Guid.Parse(page.CssId), persistedStyle.Id);
        Assert.Equal("body { color: black; }", persistedStyle.CssContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StalePageWrite_PreservesNewerStyleSheet(bool permanentlyDelete)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        await using var db = new BlogDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var page = CreatePageEntity(Guid.NewGuid());
        page.IsDeleted = permanentlyDelete;
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(ct);

        await using var staleDb = new BlogDbContext(options);
        await staleDb.BlogPage.SingleAsync(ct);

        var edit = new UpdatePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<UpdatePageCommandHandler>>());
        var request = CreateEditPageRequest();
        request.CssContent = "body { color: blue; }";
        await edit.HandleAsync(new UpdatePageCommand(page.Id, request), ct);

        var events = new Mock<IEventMediator>(MockBehavior.Strict);
        if (permanentlyDelete)
        {
            var delete = new DeletePageCommandHandler(staleDb, events.Object, Mock.Of<ILogger<DeletePageCommandHandler>>());
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => delete.HandleAsync(new DeletePageCommand(page.Id), ct));
        }
        else
        {
            var clear = new UpdatePageCommandHandler(staleDb, events.Object, Mock.Of<ILogger<UpdatePageCommandHandler>>());
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => clear.HandleAsync(new UpdatePageCommand(page.Id, CreateEditPageRequest()), ct));
        }

        var persistedPage = await db.BlogPage.AsNoTracking().SingleAsync(ct);
        var persistedStyle = await db.StyleSheet.AsNoTracking().SingleAsync(ct);
        Assert.Equal(Guid.Parse(persistedPage.CssId), persistedStyle.Id);
        Assert.Equal(request.CssContent, persistedStyle.CssContent);
    }

    private static StyleSheetEntity CreateStyleSheet(PageEntity page) => new()
    {
        Id = Guid.Parse(page.CssId),
        FriendlyName = "page_" + page.Slug,
        CssContent = "body { color: black; }",
        LastModifiedTimeUtc = page.CreateTimeUtc
    };

    private static EditPageRequest CreateEditPageRequest()
    {
        return new EditPageRequest
        {
            Title = "Test Page",
            Slug = "test-page",
            MetaDescription = "Meta description",
            RawHtmlContent = "<p>Hello</p>",
            CssContent = null,
            HideSidebar = false,
            IsPublished = true
        };
    }

    private static PageEntity CreatePageEntity(Guid id)
    {
        return new PageEntity
        {
            Id = id,
            Title = "Old Page",
            Slug = "old-page",
            MetaDescription = "Old meta",
            HtmlContent = "<p>Old</p>",
            CssId = Guid.NewGuid().ToString(),
            HideSidebar = true,
            IsPublished = false,
            CreateTimeUtc = DateTime.UtcNow.AddDays(-2),
            UpdateTimeUtc = DateTime.UtcNow.AddDays(-1)
        };
    }
}
