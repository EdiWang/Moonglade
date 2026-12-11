using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.ActivityLog;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Theme;
using Moonglade.Web.Controllers;
using Moonglade.Web.Tests.TestSupport;
using Moq;
using System.Net;
using System.Net.Http.Json;

namespace Moonglade.Web.Tests.Controllers;

public class ThemeCacheTests
{
    [Fact]
    public async Task Delete_RejectsActiveColorWithoutInvalidationOrAuditUntilAnotherColorIsApplied()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, includeSettings: true,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(ThemeController)]);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        using var token = await client.GetAsync("/test/antiforgery", ct);
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));

        using var created = await client.PostAsJsonAsync("/api/theme",
            new CreateThemeRequest { Name = "Forest", AccentColor = "#23675b" }, ct);
        created.EnsureSuccessStatusCode();
        var id = await created.Content.ReadFromJsonAsync<int>(ct);
        var original = fixture.Store.Config.Capture().AppearanceSettings.ThemeId;
        Assert.NotEqual(original, id);
        using var apply = await client.PatchAsJsonAsync("/api/settings/appearance", new Dictionary<string, int> { ["ThemeId"] = id }, ct);
        Assert.Equal(HttpStatusCode.NoContent, apply.StatusCode);
        var themes = fixture.App.Services.GetRequiredService<ThemeCacheInvalidator>();
        var key = themes.GetCacheKey(id);
        using var blocked = await client.DeleteAsync($"/api/theme/{id}", ct);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal(key, themes.GetCacheKey(id));
        Assert.DoesNotContain(await fixture.Store.ReadLogsAsync(ct), log => log.EventKey == ActivityEvents.ThemeDeleted);

        using var undo = await client.PatchAsJsonAsync("/api/settings/appearance", new Dictionary<string, int> { ["ThemeId"] = original }, ct);
        Assert.Equal(HttpStatusCode.NoContent, undo.StatusCode);
        using var deleted = await client.DeleteAsync($"/api/theme/{id}", ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.NotEqual(key, themes.GetCacheKey(id));
        Assert.Single(await fixture.Store.ReadLogsAsync(ct), log => log.EventKey == ActivityEvents.ThemeDeleted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ThemeChanges_InvalidateOnlyAfterSuccessfulCommands(bool delete, bool success)
    {
        var themes = new ThemeCacheInvalidator();
        var key = themes.GetCacheKey(1);
        var commands = new Mock<ICommandMediator>();
        commands.Setup(m => m.SendAsync(It.IsAny<CreateThemeCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(success ? 1 : -1);
        commands.Setup(m => m.SendAsync(It.IsAny<DeleteThemeCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(success ? OperationCode.Done : OperationCode.ObjectNotFound);
        var controller = new ThemeController(commands.Object, themes, new BlogConfig(), new ConfigurationWriteGate(),
            Mock.Of<Microsoft.Extensions.Logging.ILogger<ThemeController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        if (delete) await controller.Delete(1);
        else await controller.Create(new CreateThemeRequest { Name = "Test", AccentColor = "#abcdef" });

        Assert.Equal(success, key != themes.GetCacheKey(1));
    }
}
