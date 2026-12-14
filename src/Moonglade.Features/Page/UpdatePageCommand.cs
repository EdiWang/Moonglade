using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public record UpdatePageCommand(Guid Id, EditPageRequest Payload) : ICommand<Guid>;

public class UpdatePageCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<UpdatePageCommandHandler> logger) : ICommandHandler<UpdatePageCommand, Guid>
{
    public async Task<Guid> HandleAsync(UpdatePageCommand request, CancellationToken ct)
    {
        var (guid, payload) = request;
        var page = await db.BlogPage.FindAsync([guid], ct);
        if (page is null || page.IsDeleted) return Guid.Empty;
        var slug = await PageSlug.RequireAvailableAsync(db, payload.Slug, guid, ct);
        var utcNow = DateTime.UtcNow;

        page.Title = payload.Title.Trim();
        page.Slug = slug;
        page.MetaDescription = payload.MetaDescription;
        page.HtmlContent = payload.RawHtmlContent;
        page.HideSidebar = payload.HideSidebar;
        page.UpdateTimeUtc = utcNow;
        page.IsPublished = payload.IsPublished;

        await PageStyleSheet.ApplyAsync(db, page, payload.CssContent, utcNow, ct);
        if (await PageSlug.SaveAsync(db, page, ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        logger.LogInformation("Page updated: {PageId}", page.Id);
        return page.Id;
    }
}