using LiteBus.Commands.Abstractions;

namespace Moonglade.Features.Comment;

public record SetCommentApprovalCommand(Guid CommentId, bool IsApproved) : ICommand<CommentApprovalOutcome>;

public enum CommentApprovalOutcome
{
    NotFound,
    Unchanged,
    Changed
}

public class SetCommentApprovalCommandHandler(BlogDbContext db)
    : ICommandHandler<SetCommentApprovalCommand, CommentApprovalOutcome>
{
    public async Task<CommentApprovalOutcome> HandleAsync(SetCommentApprovalCommand request, CancellationToken ct)
    {
        var comment = db.Comment.Where(c => c.Id == request.CommentId);
        var updated = await comment.Where(c => c.IsApproved != request.IsApproved)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IsApproved, request.IsApproved), ct);

        if (updated > 0) return CommentApprovalOutcome.Changed;
        return await comment.AnyAsync(ct) ? CommentApprovalOutcome.Unchanged : CommentApprovalOutcome.NotFound;
    }
}
