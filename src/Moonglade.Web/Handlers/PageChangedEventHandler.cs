using LiteBus.Events.Abstractions;
using Moonglade.Features.Page;

namespace Moonglade.Web.Handlers;

public class PageChangedEventHandler(PageCacheInvalidator pages, PostCacheInvalidator posts) : IEventHandler<PageChangedEvent>
{
    public Task HandleAsync(PageChangedEvent request, CancellationToken ct)
    {
        pages.Invalidate();
        posts.InvalidateSiteMap();
        return Task.CompletedTask;
    }
}
