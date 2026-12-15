using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record DraftRecycleVersion(DateTime? ExpectedModifiedUtc);

public record DeletePostCommand(Guid Id, bool SoftDelete = false, Guid? ActorId = null, DateTime? ExpectedDeletion = null, bool CheckDeletion = false) : ICommand
{
    public DraftRecycleVersion DraftVersion { get; init; }
}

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
            if (request.DraftVersion is { } version &&
                (post.PostStatus != PostStatus.Draft || post.ScheduledPublishTimeUtc.HasValue ||
                 post.LastModifiedUtc != version.ExpectedModifiedUtc))
                throw new PostChangedException(guid);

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
