using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public enum RestoreMode { Automatic, Original, Draft, Reschedule, Publish }

public record RestorePostCommand(Guid Id, RestoreMode Mode = RestoreMode.Automatic,
    DateTime? NewTimeUtc = null, DateTime? ExpectedDeletedAtUtc = null, bool CheckDeletion = false) : ICommand<PostStatus?>;

public class RestorePostCommandHandler(
    BlogDbContext db,
    ILogger<RestorePostCommandHandler> logger,
    IEventMediator eventMediator,
    TimeProvider clock) : ICommandHandler<RestorePostCommand, PostStatus?>
{
    public async Task<PostStatus?> HandleAsync(RestorePostCommand request, CancellationToken ct)
    {
        var post = await db.Post.FindAsync([request.Id], ct);
        if (post is not { IsDeleted: true } || request.CheckDeletion && request.ExpectedDeletedAtUtc != post.DeletedAtUtc)
            throw new RecycleBinChangedException();

        var now = clock.GetUtcNow().UtcDateTime;
        if (!PostEntityHelper.Restore(post, request.Mode, now, request.NewTimeUtc)) return null;
        await PostEntityHelper.SaveWithRoutesAsync(db, [post], ct);
        await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        logger.LogInformation("Post [{PostId}] restored as {Status}", request.Id, post.PostStatus);
        return post.PostStatus;
    }
}
