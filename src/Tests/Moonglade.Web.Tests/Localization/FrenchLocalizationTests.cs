using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moonglade.Auth;
using Moonglade.Web.Extensions;
using Moonglade.Web.Tests.TestSupport;
using System.Globalization;
using System.Reflection;

namespace Moonglade.Web.Tests.Localization;

public class FrenchLocalizationTests
{
    [Theory]
    [InlineData("header", "fr-FR|fr-FR|12,50|09/11/2026")]
    [InlineData("cookie", "fr-FR|fr-FR|12,50|09/11/2026")]
    [InlineData("query", "fr-FR|fr-FR|12,50|09/11/2026")]
    [InlineData("default", "en-US|en-US|12.50|11/9/2026")]
    public async Task ProductionPipeline_SelectsFrenchAndPreservesEnglishDefault(string source, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var getCultures = typeof(Program).GetMethod("GetSupportedCultures", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(getCultures);
        var cultures = Assert.IsType<List<CultureInfo>>(getCultures.Invoke(null, null));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddProblemDetails();
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter();
        builder.Services.AddResponseCompression();
        builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
        await using var accountFixture = new LocalAccountPageFixture(required: false);
        await accountFixture.InitializeAsync();
        builder.Services.AddSingleton(accountFixture.Accounts);
        builder.Services.Configure<AuthenticationSettings>(options => options.Totp.Required = false);
        await using var app = builder.Build();
        app.UseMoongladeRequestPipeline(cultures);
        app.Run(context =>
        {
            return context.Response.WriteAsync(
                $"{CultureInfo.CurrentCulture.Name}|{CultureInfo.CurrentUICulture.Name}|{12.5m:N2}|{new DateTime(2026, 11, 9):d}", ct);
        });
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        if (source == "header") client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr-FR");
        if (source == "cookie")
        {
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");
            client.DefaultRequestHeaders.Add("Cookie",
                $"{CookieRequestCultureProvider.DefaultCookieName}={CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("fr-FR"))}");
        }

        var path = source == "query" ? "/?culture=fr-FR&ui-culture=fr-FR" : "/";
        Assert.Equal(expected, await client.GetStringAsync(path, ct));
    }

    [Fact]
    public async Task AdminMenu_LocalizedLabelsRemainDataRatherThanJavaScriptSource()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr-FR");

        var menu = await client.GetStringAsync("/admin/menu", ct);
        Assert.Contains("x-text=\"editingIndex !== null ? $el.dataset.editTitle : $el.dataset.addTitle\"", menu);
        Assert.Contains("x-text=\"editingSubIndex !== null ? $el.dataset.editTitle : $el.dataset.addTitle\"", menu);
    }
}
