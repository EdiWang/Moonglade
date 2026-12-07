using LiteBus.Commands.Abstractions;
using Moonglade.ActivityLog;

namespace Moonglade.Features.Comment;

public record SetCommentApprovalCommand(Guid CommentId, bool IsApproved, CreateActivityLogCommand Activity)
    : ICommand<CommentApprovalOutcome>;

public enum CommentApprovalOutcome
{
    NotFound,
    Unchanged,
    Changed
}

public class SetCommentApprovalCommandHandler(BlogDbContext db)
    : ICommandHandler<SetCommentApprovalCommand, CommentApprovalOutcome>
{
    public Task<CommentApprovalOutcome> HandleAsync(SetCommentApprovalCommand request, CancellationToken ct)
    {
        var comment = db.Comment.Where(c => c.Id == request.CommentId);
        long? activityId = null;
        var readOnlyOutcome = false;
        return db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            async token =>
            {
                activityId = null;
                readOnlyOutcome = false;
                var updated = await comment.Where(c => c.IsApproved != request.IsApproved)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IsApproved, request.IsApproved), token);
                if (updated == 0)
                {
                    var exists = await comment.AnyAsync(token);
                    readOnlyOutcome = true;
                    return exists ? CommentApprovalOutcome.Unchanged : CommentApprovalOutcome.NotFound;
                }

                var activity = db.ActivityLog.Add(request.Activity.CreateEntry());
                try
                {
                    await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
                    activityId = activity.Property(a => a.Id).CurrentValue;
                }
                finally
                {
                    activity.State = EntityState.Detached;
                }
                return CommentApprovalOutcome.Changed;
            },
            // The audit identity proves that this transaction committed even if another request flipped the comment back.
            async token => readOnlyOutcome || (activityId is long id && await db.ActivityLog.AnyAsync(a => a.Id == id, token)),
            ct);
    }
}
