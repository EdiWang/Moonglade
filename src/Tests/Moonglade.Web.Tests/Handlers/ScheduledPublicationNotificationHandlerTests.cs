using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moonglade.BackgroundServices;
using Moonglade.Configuration;
using Moonglade.Features.Post;
using Moonglade.Web.Handlers;
using Moonglade.Web.Services;
using Moonglade.Web.Tests.TestSupport;

namespace Moonglade.Web.Tests.Handlers;

public class ScheduledPublicationNotificationHandlerTests
{
    [Theory]
    [InlineData(true, true, "10")]
    [InlineData(true, false, "10")]
    [InlineData(false, true, "10")]
    [InlineData(true, true, "invalid")]
    public async Task Dispatch_UsesPublicationHistoryAndChannelSettings(bool mentions, bool key, string interval)
    {
        var ct = TestContext.Current.CancellationToken;
        var capture = new PublicationCapture { FailFirstMention = true };
        var services = new ServiceCollection();
        capture.Register(services);
        using var provider = services.BuildServiceProvider();
        using var queue = new CannonService(NullLogger<CannonService>.Instance, provider.GetRequiredService<IServiceScopeFactory>());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IndexNow:ApiKey"] = key ? "synthetic-key" : " ",
            ["IndexNow:MinimalIntervalMinutes"] = interval
        }).Build();
        var clock = new FixedClock();
        var dispatcher = new PostPublicationDispatcher(config, queue, clock, NullLogger<PostPublicationDispatcher>.Instance);
        var blog = new BlogConfig(new BlogSettingsSnapshot
        {
            SEOSettings = new SEOSettings { CanonicalPrefix = "https://site.example/news" },
            AdvancedSettings = new AdvancedSettings { EnableWebmention = mentions }
        });
        var now = clock.GetUtcNow().UtcDateTime;
        var boundary = now.AddMinutes(-10);
        ScheduledPostPublication Item(string slug, DateTime? previous, bool first = false)
        {
            var id = Guid.NewGuid();
            return new(id, $"Title {slug}", now, new PostPublication(id, slug, $"Body {slug}", first, previous));
        }

        var handler = new ScheduledPublicationNotificationHandler(blog, dispatcher);
        await handler.HandleAsync(new([
            Item("first", now.AddSeconds(-1), true),
            Item("recent", boundary.AddTicks(1)),
            Item("exact", boundary),
            Item("older", boundary.AddTicks(-1)),
            Item("unknown", null)
        ]), ct);
        await PublicationCapture.DrainAsync(queue, ct);

        const string root = "https://site.example/news/post/";
        string[] mentioned = mentions ? ["first", "recent", "exact", "older", "unknown"] : [];
        Assert.Equal(mentioned.Select(slug => (root + slug, $"Body {slug}")), capture.Mentions);
        string[] indexed = key && interval == "10" ? [root + "first", root + "older", root + "unknown"] : [];
        Assert.Equal(indexed, capture.Indexed);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    }
}
