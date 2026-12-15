using Moonglade.Data;
using Moonglade.Data.Entities;

namespace Moonglade.Theme.Tests;

public class DeleteThemeCommandTests
{
    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new BlogDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_ThemeNotFound_ReturnsObjectNotFound()
    {
        // Arrange
        var command = new DeleteThemeCommand(999, 100);
        using var db = CreateDbContext();
        var handler = new DeleteThemeCommandHandler(db);

        // Act
        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(OperationCode.ObjectNotFound, result);
    }

    [Fact]
    public async Task HandleAsync_SystemTheme_ReturnsCanceled()
    {
        // Arrange
        using var db = CreateDbContext();
        var systemTheme = new BlogThemeEntity
        {
            Id = 1,
            ThemeName = "System Theme",
            ThemeType = ThemeType.System,
            CssRules = "{}"
        };
        db.BlogTheme.Add(systemTheme);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var command = new DeleteThemeCommand(1, 100);
        var handler = new DeleteThemeCommandHandler(db);

        // Act
        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(OperationCode.Canceled, result);
        Assert.NotNull(await db.BlogTheme.FindAsync([1], TestContext.Current.CancellationToken)); // Still exists
    }

    [Theory]
    [InlineData(2, OperationCode.Canceled)]
    [InlineData(100, OperationCode.Done)]
    public async Task HandleAsync_UserTheme_OnlyDeletesInactiveThemes(int activeId, OperationCode expected)
    {
        // Arrange
        using var db = CreateDbContext();
        var userTheme = new BlogThemeEntity
        {
            Id = 2,
            ThemeName = "Custom User Theme",
            ThemeType = ThemeType.User,
            CssRules = """{"--primary-color": "#ff0000"}""",
            AdditionalProps = """{"darkMode": true}"""
        };
        db.BlogTheme.Add(userTheme);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var command = new DeleteThemeCommand(2, activeId);
        var handler = new DeleteThemeCommandHandler(db);

        // Act
        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, result);
        Assert.Equal(activeId == 2, await db.BlogTheme.AnyAsync(t => t.Id == 2, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_CancellationRequested_ThrowsOperationCanceledException()
    {
        // Arrange
        using var db = CreateDbContext();
        db.BlogTheme.Add(new BlogThemeEntity
        {
            Id = 1,
            ThemeName = "Theme",
            ThemeType = ThemeType.User,
            CssRules = "{}"
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var command = new DeleteThemeCommand(1, 100);
        var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var handler = new DeleteThemeCommandHandler(db);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.HandleAsync(command, cts.Token));
    }
}
