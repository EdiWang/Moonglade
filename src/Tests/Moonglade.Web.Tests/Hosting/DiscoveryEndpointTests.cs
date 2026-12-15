using Edi.CacheAside.InMemory;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.Auth;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Web.Extensions;
using Moq;
using System.Net;

namespace Moonglade.Web.Tests.Hosting;

public class DiscoveryEndpointTests
{
    [Fact]
    public async Task Sitemap_UsesCurrentSettingsWithoutRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var disabled = new BlogSettingsSnapshot
        {
            SEOSettings = new SEOSettings { EnableSiteMap = false }
        };
        var config = new BlogConfig(disabled);

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);

        var queries = new Mock<IQueryMediator>();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers();
        builder.Services.AddRazorPages();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton<IBlogConfig>(config);
        builder.Services.AddSingleton<IOwnerProfileReader>(new Moonglade.Web.Tests.TestSupport.TestOwnerProfileReader());
        builder.Services.AddSingleton<PostCacheInvalidator>();
        builder.Services.AddInMemoryCacheAside();
        builder.Services.AddSingleton(queries.Object);
        builder.Services.AddDbContext<BlogDbContext>(options => options.UseSqlite(connection));

        await using var app = builder.Build();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync(ct);
        }

        app.MapMoongladeEndpoints();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();

        using var before = await client.GetAsync("/sitemap.xml", ct);
        Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);

        config.Publish(disabled with
        {
            SEOSettings = new SEOSettings { EnableSiteMap = true }
        });
        using var enabled = await client.GetAsync("/sitemap.xml", ct);
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.Equal("text/xml", enabled.Content.Headers.ContentType?.MediaType);

        config.Publish(disabled);
        using var after = await client.GetAsync("/sitemap.xml", ct);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }
}
