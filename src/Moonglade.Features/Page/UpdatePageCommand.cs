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
        var page = await db.BlogPage.FindAsync([guid], ct) ?? throw new InvalidOperationException($"PageEntity with Id '{guid}' not found.");
        var utcNow = DateTime.UtcNow;

        page.Title = payload.Title.Trim();
        page.Slug = payload.Slug.ToLower().Trim();
        page.MetaDescription = payload.MetaDescription;
        page.HtmlContent = payload.RawHtmlContent;
        page.HideSidebar = payload.HideSidebar;
        page.UpdateTimeUtc = utcNow;
        page.IsPublished = payload.IsPublished;

        await PageStyleSheet.ApplyAsync(db, page, payload.CssContent, utcNow, ct);
        if (await db.SaveChangesAsync(ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        logger.LogInformation("Page updated: {PageId}", page.Id);
        return page.Id;
    }
}