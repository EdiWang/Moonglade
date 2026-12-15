using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public record CreatePageCommand(EditPageRequest Payload) : ICommand<Guid>;

public class CreatePageCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<CreatePageCommandHandler> logger) : ICommandHandler<CreatePageCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreatePageCommand request, CancellationToken ct)
    {
        var payload = request.Payload;
        var uid = Guid.NewGuid();
        var utcNow = DateTime.UtcNow;

        var page = new PageEntity
        {
            Id = uid,
            Title = payload.Title.Trim(),
            Slug = await PageSlug.RequireAvailableAsync(db, payload.Slug, uid, ct),
            MetaDescription = payload.MetaDescription,
            CreateTimeUtc = utcNow,
            UpdateTimeUtc = utcNow,
            HtmlContent = payload.RawHtmlContent,
            HideSidebar = payload.HideSidebar,
            IsPublished = payload.IsPublished
        };

        await PageStyleSheet.ApplyAsync(db, page, payload.CssContent, utcNow, ct);
        db.BlogPage.Add(page);
        if (await PageSlug.SaveAsync(db, page, ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        logger.LogInformation("Created page: {PageId}", uid);
        return uid;
    }
}