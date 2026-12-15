using LiteBus.Events.Abstractions;

namespace Moonglade.Web.Handlers;

public class ConfigurationChangedEventHandler(PostCacheInvalidator posts, ThemeCacheInvalidator themes)
    : IEventHandler<ConfigurationChangedEvent>
{
    public Task HandleAsync(ConfigurationChangedEvent request, CancellationToken ct)
    {
        if (request.Names.Any(name => name is nameof(GeneralSettings) or nameof(SEOSettings) or nameof(FeedSettings) or nameof(ImageSettings)))
            posts.InvalidateFeeds();
        if (request.Names.Any(name => name is nameof(GeneralSettings) or nameof(SEOSettings)))
            posts.InvalidateSiteMap();
        if (request.Names.Contains(nameof(AppearanceSettings))) themes.Invalidate();
        return Task.CompletedTask;
    }
}
