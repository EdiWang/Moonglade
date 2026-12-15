using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record RestorePostCommand(Guid Id, DateTime? ExpectedDeletedAtUtc = null) : ICommand<PostStatus>;

public class RestorePostCommandHandler(
    BlogDbContext db,
    ILogger<RestorePostCommandHandler> logger,
    IEventMediator eventMediator,
    TimeProvider clock) : ICommandHandler<RestorePostCommand, PostStatus>
{
    public async Task<PostStatus> HandleAsync(RestorePostCommand request, CancellationToken ct)
    {
        var post = await db.Post.FindAsync([request.Id], ct);
        if (post is not { IsDeleted: true } || request.ExpectedDeletedAtUtc != post.DeletedAtUtc)
            throw new RecycleBinChangedException();

        var now = clock.GetUtcNow().UtcDateTime;
        PostEntityHelper.Restore(post, now);
        await db.SaveChangesAsync(ct);
        await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        logger.LogInformation("Post [{PostId}] restored as {Status}", request.Id, post.PostStatus);
        return post.PostStatus;
    }
}
