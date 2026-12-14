using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public sealed class PageChangedException : Exception;

public record DeletePageResult(OperationCode Code, DateTime? DeletedAtUtc = null);

public record DeletePageCommand(Guid Id, bool SoftDelete = false, Guid? ActorId = null,
    DateTime? ExpectedDeletion = null, bool CheckDeletion = false) : ICommand<DeletePageResult>;

public class DeletePageCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<DeletePageCommandHandler> logger) : ICommandHandler<DeletePageCommand, DeletePageResult>
{
    public async Task<DeletePageResult> HandleAsync(DeletePageCommand request, CancellationToken ct)
    {
        var page = await db.BlogPage.FindAsync([request.Id], ct);
        if (page == null) return new(OperationCode.ObjectNotFound);
        if (page.IsDeleted == request.SoftDelete || request.CheckDeletion && page.DeletedAtUtc != request.ExpectedDeletion)
            throw new PageChangedException();

        if (request.SoftDelete)
        {
            page.IsDeleted = true;
            var now = DateTime.UtcNow;
            // PostgreSQL stores microseconds. Use the persisted precision for Undo on both providers.
            page.DeletedAtUtc = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
            page.DeletedByAccountId = request.ActorId;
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

        return new(OperationCode.Done, request.SoftDelete ? page.DeletedAtUtc : null);
    }
}