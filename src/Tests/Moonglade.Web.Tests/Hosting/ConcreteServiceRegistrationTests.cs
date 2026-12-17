using LiteBus.Outbox.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moonglade.Data;
using Moonglade.Data.PostgreSql;
using Moonglade.Data.SqlServer;
using Moonglade.ImageStorage;
using Moonglade.Setup;
using Moonglade.Syndication;
using Moonglade.Web.Extensions;
using Moonglade.Web.Services;
using Moq;

namespace Moonglade.Web.Tests.Hosting;

public class ConcreteServiceRegistrationTests
{
    [Theory]
    [InlineData(true, 587, false)]
    [InlineData(true, 587, true)]
    [InlineData(true, 0, false)]
    [InlineData(false, 587, false)]
    public async Task EmailDelivery_UsesNativeOptionsAndRequiresAvailableSmtp(bool enabled, int port, bool customize)
    {
        var configuration = new ConfigurationManager
        {
            ["ConnectionStrings:DatabaseProvider"] = "PostgreSql",
            ["ConnectionStrings:MoongladeDatabase"] = "Host=localhost;Database=registration-test",
            ["ImageStorage:CacheMinutes"] = "60",
            ["Email:Enabled"] = enabled.ToString(),
            ["Email:SmtpServer"] = "smtp.example.test",
            ["Email:SmtpPort"] = port.ToString(),
            ["Email:SmtpUserName"] = "sender@example.test",
            ["Email:SmtpPassword"] = "test"
        };
        if (customize)
        {
            configuration["LiteBus:Outbox:Cleanup:Retention"] = "7.00:00:00";
            configuration["LiteBus:Outbox:Host:PollInterval"] = "00:00:12";
            configuration["LiteBus:Outbox:Processor:Retry:MaxAttempts"] = "4";
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMoongladeWebServices(configuration, []);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var cleanup = provider.GetRequiredService<OutboxCleanupHostOptions>();
        Assert.True(cleanup.Enabled);
        Assert.Equal(TimeSpan.FromDays(customize ? 7 : 30), cleanup.Retention);
        if (!enabled || port == 0)
        {
            Assert.Null(provider.GetService<IOutboxProcessorControl>());
            return;
        }

        Assert.Single(provider.GetServices<IOutboxProcessorControl>());
        var host = provider.GetRequiredService<OutboxProcessorHostOptions>();
        Assert.Equal(TimeSpan.FromSeconds(customize ? 12 : 30), host.PollInterval);
        var retry = provider.GetRequiredService<OutboxProcessorOptions>().Retry;
        Assert.Equal(customize ? 4 : 3, retry.MaxAttempts);
        Assert.Equal(TimeSpan.FromMinutes(1), retry.InitialDelay);
        Assert.NotNull(retry.IsPermanentFailure);
    }

    [Theory]
    [InlineData("PostgreSql", "Host=localhost;Database=registration-test")]
    [InlineData("SqlServer", "Server=localhost;Database=registration-test;Integrated Security=true")]
    public async Task WebServices_ResolveConcreteServicesWithTheirOriginalLifetimes(string databaseProvider, string connectionString)
    {
        var imageRoot = Path.Combine(Path.GetTempPath(), "moonglade-registration-tests", Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DatabaseProvider"] = databaseProvider,
            ["ConnectionStrings:MoongladeDatabase"] = connectionString,
            ["ImageStorage:FileSystemPath"] = Path.Combine(imageRoot, "primary"),
            ["ImageStorage:OriginalFileSystemPath"] = Path.Combine(imageRoot, "original")
        }).Build();
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns("Development");
        environment.SetupGet(value => value.ApplicationName).Returns(typeof(Program).Assembly.GetName().Name!);
        environment.SetupGet(value => value.WebRootPath).Returns(imageRoot);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(environment.Object);
        services.AddSingleton(environment.Object);
        services.AddMoongladeWebServices(configuration, []);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("blog.example.com");
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        if (databaseProvider == "PostgreSql")
            AssertStorage<PostgreSqlBlogDbContext>(first.ServiceProvider);
        else
            AssertStorage<SqlServerBlogDbContext>(first.ServiceProvider);

        foreach (var type in new[] { typeof(ImageUploadValidator), typeof(CommentSubmissionGuard), typeof(AvatarCacheInvalidator) })
        {
            Assert.Same(first.ServiceProvider.GetRequiredService(type), second.ServiceProvider.GetRequiredService(type));
        }

        foreach (var type in new[]
        {
            typeof(BlogDbContext), typeof(StartUpInitializer), typeof(ConfigInitializer),
            typeof(SyndicationDataSource), typeof(DatedGuidFileNameGenerator)
        })
        {
            var service = first.ServiceProvider.GetRequiredService(type);
            Assert.Same(service, first.ServiceProvider.GetRequiredService(type));
            Assert.NotSame(service, second.ServiceProvider.GetRequiredService(type));
        }

        Assert.NotSame(first.ServiceProvider.GetRequiredService<SiteIconBuilder>(), first.ServiceProvider.GetRequiredService<SiteIconBuilder>());
    }

    private static void AssertStorage<TContext>(IServiceProvider services) where TContext : BlogDbContext
    {
        var request = services.GetRequiredService<BlogDbContext>();
        Assert.Same(request, services.GetRequiredService<TContext>());
        using var independent = services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContext();
        Assert.NotSame(request, independent);
        Assert.Same(request.Model, independent.Model);
        Assert.NotNull(services.GetRequiredService<IOutboxStore>());
        Assert.NotNull(services.GetRequiredService<IOutboxLeaseStore>());
        Assert.NotNull(services.GetRequiredService<IOutboxStateWriter>());
    }
}
