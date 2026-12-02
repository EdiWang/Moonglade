using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.Options;
using Moonglade.Data.Entities;
using Moonglade.Widgets;

namespace Moonglade.Web.ViewComponents;

public class WidgetsViewComponent(
    IQueryMediator queryMediator,
    ICacheAside cache,
    WidgetCacheInvalidator widgetCache,
    IOptionsMonitor<PageCacheOptions> cacheOptions) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(WidgetRegion region, IReadOnlyList<WidgetEntity> draft = null)
    {
        var widgets = draft ?? await cache.GetOrCreateAsync(BlogCachePartition.General.ToString(), widgetCache.CacheKey, async () =>
        {
            var data = await queryMediator.QueryAsync(new ListWidgetsQuery());
            return data;
        }, cacheOptions.CurrentValue.WidgetLifetime);

        var filtered = widgets
            .Where(w => w.IsEnabled && w.Region == region)
            .ToList();

        return View("/Pages/Components/Widgets/Default.cshtml", filtered);
    }
}
