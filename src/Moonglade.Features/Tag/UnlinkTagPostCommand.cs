using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Moonglade.Features.Post;

namespace Moonglade.Features.Tag;

public record UnlinkTagPostCommand(int TagId, Guid PostId) : ICommand;

public class UnlinkTagPostCommandHandler(BlogDbContext db, IEventMediator eventMediator)
    : ICommandHandler<UnlinkTagPostCommand>
{
    public async Task HandleAsync(UnlinkTagPostCommand request, CancellationToken ct)
    {
        var link = db.PostTag.Where(pt => pt.TagId == request.TagId && pt.PostId == request.PostId);
        var rows = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            token => link.ExecuteDeleteAsync(token),
            async token => !await link.AnyAsync(token),
            ct);

        if (rows > 0)
        {
            await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        }
    }
}
