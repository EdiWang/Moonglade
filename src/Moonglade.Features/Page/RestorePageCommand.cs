using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public record RestorePageCommand(Guid Id) : ICommand;

public class RestorePageCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<RestorePageCommandHandler> logger) : ICommandHandler<RestorePageCommand>
{
    public async Task HandleAsync(RestorePageCommand request, CancellationToken ct)
    {
        var page = await db.BlogPage.FindAsync([request.Id], ct);
        if (page == null) return;

        page.IsDeleted = false;
        if (await db.SaveChangesAsync(ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        logger.LogInformation("Page [{PageId}] restored", request.Id);
    }
}
