using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public enum ScheduleAction { Reschedule, Publish, Cancel, Recycle, Schedule }

public enum ScheduleResult { Changed, Unchanged, Conflict, InvalidTime }

public record ChangeScheduleCommand(Guid Id, ScheduleAction Action, DateTime? ExpectedScheduleUtc,
    DateTime? ExpectedModifiedUtc, DateTime? NewTimeUtc, Guid? ActorId = null) : ICommand<ScheduleResult>;

public class ChangeScheduleCommandHandler(BlogDbContext db, IEventMediator events, TimeProvider clock,
    ILogger<ChangeScheduleCommandHandler> logger)
    : ICommandHandler<ChangeScheduleCommand, ScheduleResult>
{
    public async Task<ScheduleResult> HandleAsync(ChangeScheduleCommand request, CancellationToken ct)
    {
        var drafts = db.Post.FilterByStatus(PostStatus.Draft);
        var eligible = request.Action == ScheduleAction.Schedule
            ? drafts.Where(p => p.ScheduledPublishTimeUtc == null)
            : drafts.Where(p => p.ScheduledPublishTimeUtc != null);
        var post = await eligible.SingleOrDefaultAsync(p => p.Id == request.Id, ct);
        if (post == null || post.ScheduledPublishTimeUtc != request.ExpectedScheduleUtc ||
            post.LastModifiedUtc != request.ExpectedModifiedUtc)
            return ScheduleResult.Conflict;

        var now = clock.GetUtcNow().UtcDateTime;
        switch (request.Action)
        {
            case ScheduleAction.Schedule:
            case ScheduleAction.Reschedule:
                if (request.NewTimeUtc is not { Kind: DateTimeKind.Utc } time || time <= now)
                    return ScheduleResult.InvalidTime;
                if (time == post.ScheduledPublishTimeUtc) return ScheduleResult.Unchanged;
                PostContentRules.RequirePublishable(post);
                post.ScheduledPublishTimeUtc = time;
                post.LastModifiedUtc = now;
                break;
            case ScheduleAction.Publish:
                await PostEntityHelper.PublishNowAsync(db, post, now, events, logger, ct);
                return ScheduleResult.Changed;
            case ScheduleAction.Cancel:
                post.ScheduledPublishTimeUtc = null;
                post.LastModifiedUtc = now;
                break;
            case ScheduleAction.Recycle:
                PostEntityHelper.Recycle(post, request.ActorId, now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }

        await PostEntityHelper.SavePostAsync(db, post, events, logger, ct);
        return ScheduleResult.Changed;
    }
}
