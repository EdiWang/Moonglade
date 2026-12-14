using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moonglade.Web.Extensions;
using Moonglade.Web.Services;
using Moonglade.Web.Tests.TestSupport;
using Moq;

namespace Moonglade.Web.Tests.Hosting;

public class ScheduledPublicationRegistrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WebServices_RegistersApplicationHandlersWithoutDiscoveringTestHandlers(bool canonical)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<BlogDbContext>().UseSqlite(connection).Options;
        var imageRoot = Path.Combine(Path.GetTempPath(), "moonglade-registration-tests", Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DatabaseProvider"] = "PostgreSql",
            ["IndexNow:ApiKey"] = "synthetic-key",
            ["IndexNow:MinimalIntervalMinutes"] = "10",
            ["ConnectionStrings:MoongladeDatabase"] = "Host=localhost;Database=not-opened-b4",
            ["ImageStorage:FileSystemPath"] = Path.Combine(imageRoot, "primary"),
            ["ImageStorage:OriginalFileSystemPath"] = Path.Combine(imageRoot, "original")
        }).Build();
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns("Testing");
        environment.SetupGet(value => value.ApplicationName).Returns(typeof(Program).Assembly.GetName().Name!);
        environment.SetupGet(value => value.WebRootPath).Returns(imageRoot);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(environment.Object);
        services.AddSingleton(environment.Object);
        services.AddMoongladeWebServices(config, []);
        // Keep production handlers, dispatcher and queue; replace the database and external senders.
        var capture = new PublicationCapture();
        capture.Register(services);
        var logger = new Mock<ILogger<PostPublicationDispatcher>>();
        services.AddSingleton(logger.Object);
        services.RemoveAll<BlogDbContext>();
        services.AddScoped(_ => new BlogDbContext(options));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.Same(provider.GetRequiredService<PostPublicationDispatcher>(),
            scope.ServiceProvider.GetRequiredService<PostPublicationDispatcher>());
        provider.GetRequiredService<BlogConfig>().Publish(new BlogSettingsSnapshot
        {
            SEOSettings = new SEOSettings { CanonicalPrefix = canonical ? "https://canonical.example/blog/" : "" },
            AdvancedSettings = new AdvancedSettings { EnableWebmention = true }
        });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("request.example");
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.EnsureCreatedAsync(ct);
        var postId = Guid.NewGuid();
        var occurrence = new DateTime(2026, 11, 1, 1, 2, 3, DateTimeKind.Utc);

        var events = scope.ServiceProvider.GetRequiredService<IEventMediator>();
        await events.PublishAsync(new ScheduledPostsPublishedEvent(Array.AsReadOnly(new[]
        {
            new ScheduledPostPublication(postId, "Captured publication title", occurrence,
                new PostPublication(postId, "2026/11/1/Automatic", "Scheduled body", true, occurrence))
        })), cancellationToken: ct);

        var row = await db.ActivityLog.AsNoTracking().SingleAsync(ct);
        Assert.Equal("post.automatically-published", row.EventKey);
        Assert.Equal(ActivityActorKind.System, row.ActorKind);
        Assert.Equal(postId.ToString(), row.TargetId);
        Assert.Equal("Captured publication title", row.TargetDisplayName);
        Assert.Equal(occurrence, row.EventTimeUtc);
        Assert.Null(row.ActorDisplayName);
        Assert.Null(row.IpAddress);
        Assert.Null(row.UserAgent);

        var queries = scope.ServiceProvider.GetRequiredService<IQueryMediator>();
        var (activity, totalCount) = await queries.QueryAsync(new ListActivityLogsQuery(), ct);
        Assert.Equal(1, totalCount);
        Assert.Single(activity);

        var commands = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        var expected = new List<(string Url, string Body)>();
        if (canonical) expected.Add(("https://canonical.example/blog/post/2026/11/1/automatic", "Scheduled body"));
        else
        {
            var warning = Assert.Single(logger.Invocations, call => Equals(call.Arguments[0], LogLevel.Warning));
            Assert.Contains(postId.ToString(), warning.Arguments[2]!.ToString());
        }
        var root = canonical ? "https://canonical.example/blog" : "https://request.example";
        foreach (var scheduled in new[] { false, true })
        {
            var slug = scheduled ? "scheduled-now" : "plain-now";
            var draft = new PostEntity
            {
                Id = Guid.NewGuid(),
                Slug = slug,
                Title = slug,
                Author = "Author",
                PostContent = $"Body {slug}",
                ContentAbstract = "Abstract",
                ContentType = "html",
                ContentLanguageCode = "en-us",
                PostStatus = PostStatus.Draft,
                CreateTimeUtc = occurrence,
                LastModifiedUtc = occurrence,
                ScheduledPublishTimeUtc = scheduled ? occurrence.AddDays(1) : null
            };
            db.Post.Add(draft);
            await db.SaveChangesAsync(ct);
            if (scheduled)
                Assert.Equal(ScheduleResult.Changed, await commands.SendAsync(new ChangeScheduleCommand(draft.Id,
                    ScheduleAction.Publish, draft.ScheduledPublishTimeUtc, occurrence, null), ct));
            else
                await commands.SendAsync(new PublishPostCommand(draft.Id), ct);
            var saved = await db.Post.AsNoTracking().SingleAsync(p => p.Id == draft.Id, ct);
            Assert.Equal(PostStatus.Published, saved.PostStatus);
            expected.Add(($"{root}/post/{saved.RouteLink}", $"Body {slug}"));
        }
        await PublicationCapture.DrainAsync(provider.GetRequiredService<CannonService>(), ct);
        Assert.Equal(expected, capture.Mentions);
        Assert.Equal(expected.Select(item => item.Url), capture.Indexed);

        var handlers = provider.GetRequiredService<ICompositionModel>().Handlers;
        Assert.DoesNotContain(handlers, h => h.HandlerType.Assembly == typeof(TestAssemblyProbeEventHandler).Assembly);
    }
}

public sealed record TestAssemblyProbeEvent : IEvent;

public sealed class TestAssemblyProbeEventHandler : IEventHandler<TestAssemblyProbeEvent>
{
    public Task HandleAsync(TestAssemblyProbeEvent request, CancellationToken ct) => Task.CompletedTask;
}
