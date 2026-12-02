using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Moonglade.Data.Entities;
using Moonglade.Features.Page;

namespace Moonglade.Web.Pages;

public class BlogPageModel(
    IQueryMediator queryMediator,
    ICacheAside cache,
    PageCacheInvalidator invalidator,
    IOptionsMonitor<PageCacheOptions> cacheOptions) : PageModel
{
    public PageEntity BlogPage { get; set; }

    public async Task<IActionResult> OnGetAsync(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return BadRequest();

        var page = await cache.GetOrCreateAsync(
            BlogCachePartition.Page.ToString(),
            invalidator.GetCacheKey(slug.ToLower()),
            async () => await queryMediator.QueryAsync(new GetPageBySlugQuery(slug), HttpContext.RequestAborted),
            cacheOptions.CurrentValue.BlogPageLifetime);

        if (page is null) return NotFound();

        BlogPage = page;

        if (page.UpdateTimeUtc.HasValue)
        {
            Response.Headers.LastModified = page.UpdateTimeUtc.Value.ToString("R");

            if (Request.Headers.TryGetValue("If-Modified-Since", out var ifModifiedSince))
            {
                if (DateTime.TryParse(ifModifiedSince, out var ifModifiedSinceDate) &&
                    page.UpdateTimeUtc.Value <= ifModifiedSinceDate)
                {
                    return StatusCode(304);
                }
            }
        }

        return Page();
    }
}