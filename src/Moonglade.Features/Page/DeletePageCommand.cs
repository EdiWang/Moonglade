using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public record DeletePageCommand(Guid Id, bool SoftDelete = false) : ICommand<OperationCode>;

public class DeletePageCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<DeletePageCommandHandler> logger) : ICommandHandler<DeletePageCommand, OperationCode>
{
    public async Task<OperationCode> HandleAsync(DeletePageCommand request, CancellationToken ct)
    {
        var page = await db.BlogPage.FindAsync([request.Id], ct);
        if (page == null) return OperationCode.ObjectNotFound;

        if (request.SoftDelete)
        {
            page.IsDeleted = true;
        }
        else
        {
            var styleSheet = await PageStyleSheet.FindAsync(db, page.CssId, ct);
            if (styleSheet is not null) db.StyleSheet.Remove(styleSheet);
            db.BlogPage.Remove(page);
        }

        if (await db.SaveChangesAsync(ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        if (request.SoftDelete)
        {
            logger.LogInformation("Soft deleted page: {PageId}", request.Id);
        }
        else
        {
            logger.LogInformation("Deleted page: {PageId}", request.Id);
        }

        return OperationCode.Done;
    }
}