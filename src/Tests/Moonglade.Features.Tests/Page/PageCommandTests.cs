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
    public async Task QuickEdit_ChangesOnlyPropertiesAndRejectsStaleUpdates()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var page = CreatePageEntity(Guid.NewGuid());
        page.IsPublished = true;
        db.BlogPage.Add(page);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var handler = new UpdatePagePropertiesCommandHandler(db, Mock.Of<IEventMediator>());
        var changes = new PageProperties(" New title ", "New description", false, page.UpdateTimeUtc);
        var request = new UpdatePagePropertiesCommand(page.Id, changes);

        await handler.HandleAsync(request, ct);
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<PageChangedException>(() => handler.HandleAsync(
            request with { Properties = changes with { Title = "Stale title" } }, ct));

        var saved = await db.BlogPage.AsNoTracking().SingleAsync(ct);
        Assert.Equal("New title", saved.Title);
        Assert.Equal("New description", saved.MetaDescription);
        Assert.False(saved.HideSidebar);
        Assert.True(saved.UpdateTimeUtc > page.UpdateTimeUtc);
        Assert.True(saved.IsPublished);
        Assert.Equal(page.Slug, saved.Slug);
        Assert.Equal(page.HtmlContent, saved.HtmlContent);
        Assert.Equal(page.CssId, saved.CssId);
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
        page.IsDeleted = true;
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new DeletePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<DeletePageCommandHandler>>());

        var result = await handler.HandleAsync(new DeletePageCommand(pageId), TestContext.Current.CancellationToken);

        Assert.Equal(OperationCode.Done, result);
        Assert.Empty(await db.BlogPage.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await db.StyleSheet.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task RecycleAndRestore_TracksActorAndVersionThenClearsMetadata(bool published, bool asUnpublished, bool expectedPublished)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var page = CreatePageEntity(Guid.NewGuid());
        page.IsPublished = published;
        var actor = Guid.NewGuid();
        db.BlogPage.Add(page);
        db.BlogAccount.Add(new BlogAccountEntity
        {
            Id = actor, DisplayName = "Editor", Email = "test@example.org", NormalizedEmail = "TEST@EXAMPLE.ORG"
        });
        await db.SaveChangesAsync(ct);

        var delete = new DeletePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<DeletePageCommandHandler>>());
        var command = new DeletePageCommand(page.Id, SoftDelete: true, ActorId: actor);
        await delete.HandleAsync(command, ct);
        var stamp = Assert.IsType<DateTime>(command.DeletedAtUtc);
        Assert.Equal(DateTimeKind.Utc, stamp.Kind);
        Assert.Equal(0, stamp.Ticks % TimeSpan.TicksPerMicrosecond);
        db.ChangeTracker.Clear();
        var item = Assert.Single(await new ListPageSegmentsQueryHandler(db).HandleAsync(new ListPageSegmentsQuery(DeletedOnly: true), ct));
        Assert.Equal(stamp, item.DeletedAtUtc);
        Assert.Equal(actor, item.DeletedByAccountId);
        Assert.Equal("Editor", item.DeletedByName);
        Assert.Equal(published, item.IsPublished);

        var restore = new RestorePageCommandHandler(db, Mock.Of<IEventMediator>(), Mock.Of<ILogger<RestorePageCommandHandler>>());
        await restore.HandleAsync(new RestorePageCommand(page.Id, asUnpublished, stamp, CheckDeletion: true), ct);
        var saved = await db.BlogPage.AsNoTracking().SingleAsync(ct);
        Assert.False(saved.IsDeleted);
        Assert.Equal(expectedPublished, saved.IsPublished);
        Assert.Null(saved.DeletedAtUtc);
        Assert.Null(saved.DeletedByAccountId);
    }

    [Fact]
    public async Task StalePageRecycleActions_PreservePageAndStyleWithoutPublishingEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext();
        var page = CreatePageEntity(Guid.NewGuid());
        db.BlogPage.Add(page);
        db.StyleSheet.Add(CreateStyleSheet(page));
        await db.SaveChangesAsync(ct);
        var events = new Mock<IEventMediator>(MockBehavior.Strict);
        var delete = new DeletePageCommandHandler(db, events.Object, Mock.Of<ILogger<DeletePageCommandHandler>>());
        var restore = new RestorePageCommandHandler(db, events.Object, Mock.Of<ILogger<RestorePageCommandHandler>>());
        await Assert.ThrowsAsync<PageChangedException>(() => delete.HandleAsync(new DeletePageCommand(page.Id), ct));
        await Assert.ThrowsAsync<PageChangedException>(() => restore.HandleAsync(new RestorePageCommand(page.Id), ct));

        page.IsDeleted = true;
        page.DeletedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var stale = page.DeletedAtUtc.Value.AddSeconds(-1);
        await Assert.ThrowsAsync<PageChangedException>(() => delete.HandleAsync(new DeletePageCommand(page.Id, SoftDelete: true), ct));
        await Assert.ThrowsAsync<PageChangedException>(() => delete.HandleAsync(new DeletePageCommand(page.Id, CheckDeletion: true), ct));
        await Assert.ThrowsAsync<PageChangedException>(() => restore.HandleAsync(new RestorePageCommand(page.Id, true, stale, true), ct));
        var empty = new EmptyPageRecycleBinCommandHandler(db, events.Object, Mock.Of<ILogger<EmptyPageRecycleBinCommandHandler>>());
        var version = EmptyPageRecycleBinCommand.Version([(page.Id, stale)]);
        await Assert.ThrowsAsync<PageChangedException>(() => empty.HandleAsync(new EmptyPageRecycleBinCommand(version), ct));
        Assert.Equal(page.DeletedAtUtc, (await db.BlogPage.AsNoTracking().SingleAsync(ct)).DeletedAtUtc);
        Assert.Equal(Guid.Parse(page.CssId), (await db.StyleSheet.AsNoTracking().SingleAsync(ct)).Id);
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
