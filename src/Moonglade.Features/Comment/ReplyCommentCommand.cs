#nullable enable

using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Configuration;
using Moonglade.Data.DTO;
using Moonglade.Utils;
using System.Text.Json.Serialization;

namespace Moonglade.Features.Comment;

public record ReplyCommentCommand(Guid CommentId, string ReplyContent, Guid? ReplyId = null) : ICommand<ReplyCommentResult>
{
    [JsonIgnore]
    public BlogSettingsSnapshot? Snapshot { get; init; }
}

public enum ReplyCommentOutcome { Saved, AlreadySaved, NotFound, NotApproved, ReplyIdConflict }

public record ReplyCommentResult(ReplyCommentOutcome Outcome, CommentReply? Reply = null);

public class ReplyCommentCommandHandler(
    ILogger<ReplyCommentCommandHandler> logger,
    BlogDbContext db,
    IBlogConfig blogConfig) : ICommandHandler<ReplyCommentCommand, ReplyCommentResult>
{
    public async Task<ReplyCommentResult> HandleAsync(ReplyCommentCommand request, CancellationToken ct)
    {
        var enableLinks = (request.Snapshot ?? blogConfig.Capture()).CommentSettings.EnableMarkdownLinks;
        var model = new CommentReplyEntity
        {
            Id = request.ReplyId ?? Guid.NewGuid(),
            ReplyContent = request.ReplyContent,
            CreateTimeUtc = DateTime.UtcNow,
            CommentId = request.CommentId
        };
        var comment = db.Comment.Where(c => c.Id == request.CommentId);
        var replies = db.CommentReply.AsNoTracking().Where(r => r.Id == model.Id);
        var inserted = false;
        ReplyCommentResult result;
        try
        {
            result = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                async token =>
                {
                    inserted = false;
                    // Hold the approved parent row until the reply commits so withdrawal and reply are ordered.
                    var approved = await comment.Where(c => c.IsApproved)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IsApproved, true), token) == 1;
                    var parent = await comment.AsNoTracking().Include(c => c.Post).SingleOrDefaultAsync(token);
                    if (parent is null) return new ReplyCommentResult(ReplyCommentOutcome.NotFound);

                    if (request.ReplyId.HasValue && await replies.SingleOrDefaultAsync(token) is { } existing)
                    {
                        return existing.CommentId == request.CommentId && existing.ReplyContent == request.ReplyContent
                            ? new ReplyCommentResult(ReplyCommentOutcome.AlreadySaved, BuildReply(existing, parent, enableLinks))
                            : new ReplyCommentResult(ReplyCommentOutcome.ReplyIdConflict);
                    }

                    if (!approved) return new ReplyCommentResult(ReplyCommentOutcome.NotApproved);

                    db.CommentReply.Add(model);
                    try
                    {
                        await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
                        inserted = true;
                    }
                    finally
                    {
                        db.Entry(model).State = EntityState.Detached;
                    }

                    return new ReplyCommentResult(ReplyCommentOutcome.Saved, BuildReply(model, parent, enableLinks));
                },
                async token => inserted && await replies.AnyAsync(r => r.CommentId == request.CommentId, token),
                ct);
        }
        catch (DbUpdateException) when (request.ReplyId.HasValue)
        {
            // A different parent can concurrently claim the same reply ID.
            if (await replies.AnyAsync(r => r.CommentId != request.CommentId, ct))
                return new ReplyCommentResult(ReplyCommentOutcome.ReplyIdConflict);
            throw;
        }

        if (result.Outcome == ReplyCommentOutcome.Saved)
            logger.LogInformation("Replied comment '{CommentId}' with reply '{ReplyId}'", request.CommentId, model.Id);
        return result;
    }

    private static CommentReply BuildReply(CommentReplyEntity reply, CommentEntity parent, bool enableLinks) =>
        new()
        {
            CommentContent = parent.CommentContent,
            CommentId = reply.CommentId,
            Email = parent.Email,
            Id = reply.Id,
            PostId = parent.PostId,
            ReplyContent = reply.ReplyContent,
            ReplyContentHtml = ContentProcessor.MarkdownToCommentHtml(reply.ReplyContent, enableLinks),
            ReplyTimeUtc = reply.CreateTimeUtc,
            RouteLink = parent.Post.RouteLink,
            Title = parent.Post.Title
        };
}
