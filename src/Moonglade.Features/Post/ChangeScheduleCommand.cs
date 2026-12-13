using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;

namespace Moonglade.Features.Post;

public enum ScheduleAction { Reschedule, Publish, Cancel, Recycle }

public enum ScheduleResult { Changed, Unchanged, Conflict, InvalidTime }

public record ChangeScheduleCommand(Guid Id, ScheduleAction Action, DateTime? ExpectedScheduleUtc,
    DateTime? ExpectedModifiedUtc, DateTime? NewTimeUtc, Guid? ActorId = null) : ICommand<ScheduleResult>
{
    public DateTime? DeletedAtUtc { get; internal set; }
}

public class ChangeScheduleCommandHandler(BlogDbContext db, IEventMediator events, TimeProvider clock)
    : ICommandHandler<ChangeScheduleCommand, ScheduleResult>
{
    public async Task<ScheduleResult> HandleAsync(ChangeScheduleCommand request, CancellationToken ct)
    {
        var post = await db.Post.FilterByStatus(PostStatus.Scheduled).SingleOrDefaultAsync(p => p.Id == request.Id, ct);
        if (post == null || post.ScheduledPublishTimeUtc != request.ExpectedScheduleUtc ||
            post.LastModifiedUtc != request.ExpectedModifiedUtc)
            return ScheduleResult.Conflict;

        var now = clock.GetUtcNow().UtcDateTime;
        switch (request.Action)
        {
            case ScheduleAction.Reschedule:
                if (request.NewTimeUtc is not { Kind: DateTimeKind.Utc } time || time <= now)
                    return ScheduleResult.InvalidTime;
                if (time == post.ScheduledPublishTimeUtc) return ScheduleResult.Unchanged;
                post.ScheduledPublishTimeUtc = time;
                post.LastModifiedUtc = now;
                break;
            case ScheduleAction.Publish:
                PostEntityHelper.SetStatus(post, PostStatus.Published, now);
                post.LastModifiedUtc = now;
                break;
            case ScheduleAction.Cancel:
                PostEntityHelper.SetStatus(post, PostStatus.Draft);
                post.LastModifiedUtc = now;
                break;
            case ScheduleAction.Recycle:
                PostEntityHelper.Recycle(post, request.ActorId, now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }

        await PostEntityHelper.SaveWithRoutesAsync(db, [post], ct);
        if (request.Action == ScheduleAction.Recycle) request.DeletedAtUtc = post.DeletedAtUtc;
        await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        return ScheduleResult.Changed;
    }
}
