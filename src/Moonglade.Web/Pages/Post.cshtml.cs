using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moonglade.Web.Rendering;

namespace Moonglade.Web.Pages;

public class PostModel(
    IOptionsMonitor<PageCacheOptions> cacheOptions,
    IBlogConfig blogConfig,
    ICacheAside cache,
    PostCacheInvalidator postCacheInvalidator,
    IQueryMediator queryMediator,
    ICommandMediator commandMediator) : PageModel
{
    public PostEntity Post { get; set; }

    public PostViewEntity PostView { get; set; }

    public bool IsViewCountEnabled => ViewData.CaptureSettings(blogConfig).ContentSettings.EnableViewCount;

    public async Task<IActionResult> OnGetAsync(int year, int month, int day, string slug)
    {
        ViewData.CaptureSettings(blogConfig);
        if (year > DateTime.UtcNow.Year || string.IsNullOrWhiteSpace(slug)) return NotFound();

        var routeLink = $"{year}/{month}/{day}/{slug}".ToLower();

        var psm = await cache.GetOrCreateAsync(BlogCachePartition.Post.ToString(), postCacheInvalidator.GetCacheKey(routeLink), async () =>
        {
            var post = await queryMediator.QueryAsync(new GetPostBySlugQuery(routeLink));
            return post;
        }, cacheOptions.CurrentValue.PostLifetime);

        if (psm is null) return NotFound();

        Post = psm;
        ViewData["TitlePrefix"] = $"{Post.Title}";

        if (IsViewCountEnabled)
        {
            await commandMediator.SendAsync(new AddRequestCountCommand(psm.Id));
            PostView = await queryMediator.QueryAsync(new GetPostViewQuery(psm.Id));
        }

        return Page();
    }
}
