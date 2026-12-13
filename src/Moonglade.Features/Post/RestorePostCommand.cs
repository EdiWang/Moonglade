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
        var expired = post.PostStatus == PostStatus.Scheduled && !(post.ScheduledPublishTimeUtc > now);
        var mode = request.Mode == RestoreMode.Automatic
            ? expired ? RestoreMode.Draft : RestoreMode.Original
            : request.Mode;

        switch (mode)
        {
            case RestoreMode.Original when !expired:
                break;
            case RestoreMode.Draft:
                if (post.PostStatus != PostStatus.Draft)
                {
                    PostEntityHelper.SetStatus(post, PostStatus.Draft);
                    post.LastModifiedUtc = now;
                }
                break;
            case RestoreMode.Reschedule when post.PostStatus == PostStatus.Scheduled:
                if (request.NewTimeUtc is not { Kind: DateTimeKind.Utc } time || time <= now) return null;
                PostEntityHelper.SetStatus(post, PostStatus.Scheduled, scheduledPublishTimeUtc: time);
                post.LastModifiedUtc = now;
                break;
            case RestoreMode.Publish when expired:
                PostEntityHelper.SetStatus(post, PostStatus.Published, now);
                post.LastModifiedUtc = now;
                break;
            default:
                throw new RecycleBinChangedException();
        }

        post.IsDeleted = false;
        post.DeletedAtUtc = null;
        post.DeletedByAccountId = null;
        await db.SaveChangesAsync(ct);
        await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        logger.LogInformation("Post [{PostId}] restored as {Status}", request.Id, post.PostStatus);
        return post.PostStatus;
    }
}
