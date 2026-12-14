using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record DeletePostCommand(Guid Id, bool SoftDelete = false, Guid? ActorId = null, DateTime? ExpectedDeletion = null, bool CheckDeletion = false) : ICommand;

public class DeletePostCommandHandler(
    BlogDbContext db,
    ILogger<DeletePostCommandHandler> logger,
    IEventMediator eventMediator
    ) : ICommandHandler<DeletePostCommand>
{
    public async Task HandleAsync(DeletePostCommand request, CancellationToken ct)
    {
        var guid = request.Id;
        var softDelete = request.SoftDelete;
        var post = await db.Post.FindAsync([guid], ct);
        if (!softDelete && (post is not { IsDeleted: true } || request.CheckDeletion && post.DeletedAtUtc != request.ExpectedDeletion))
            throw new RecycleBinChangedException();
        if (post == null) throw new PostChangedException(guid);

        if (softDelete)
        {
            PostEntityHelper.Recycle(post, request.ActorId, DateTime.UtcNow);
        }
        else
        {
            db.Post.Remove(post);
        }

        if (await db.SaveChangesAsync(ct) > 0)
        {
            await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        }

        logger.LogInformation("Post {PostId} deleted", guid);
    }
}
