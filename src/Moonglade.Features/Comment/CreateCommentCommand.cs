#nullable enable

using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Configuration;
using Moonglade.Data.DTO;
using Moonglade.Features.Post;
using System.Text.Json.Serialization;

namespace Moonglade.Features.Comment;

public record CreateCommentCommand(
    Guid PostId,
    CommentRequest Payload,
    string IpAddress,
    [property: JsonIgnore] BlogSettingsSnapshot Snapshot) : ICommand<CommentDetailedItem?>;

public class CreateCommentCommandHandler(
    ILogger<CreateCommentCommandHandler> logger,
    BlogDbContext db
) : ICommandHandler<CreateCommentCommand, CommentDetailedItem?>
{
    public async Task<CommentDetailedItem?> HandleAsync(CreateCommentCommand request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Payload, nameof(request.Payload));

        var settings = request.Snapshot.CommentSettings;
        var postInfo = await db.Post
            .FilterByStatus(PostStatus.Published)
            .Where(p => p.Id == request.PostId && p.CommentEnabled)
            .Select(p => new CommentPostInfo(p.Title, p.PubDateUtc))
            .FirstOrDefaultAsync(ct);

        if (postInfo is null)
        {
            logger.LogInformation("Post {PostId} is unavailable for comments.", request.PostId);
            return null;
        }

        if (settings.CloseCommentAfterDays > 0)
        {
            var daysSincePublished = (DateTime.UtcNow.Date - postInfo.PubDateUtc.GetValueOrDefault()).Days;
            if (daysSincePublished > settings.CloseCommentAfterDays)
            {
                logger.LogInformation("Comments are closed for post {PostId} after {Days} days.", request.PostId, daysSincePublished);
                return null;
            }
        }

        var comment = new CommentEntity
        {
            Id = Guid.NewGuid(),
            Username = request.Payload.Username,
            CommentContent = request.Payload.Content,
            PostId = request.PostId,
            CreateTimeUtc = DateTime.UtcNow,
            Email = request.Payload.Email,
            IPAddress = request.IpAddress,
            IsApproved = !settings.RequireCommentReview
        };

        db.Comment.Add(comment);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("New comment created: {CommentId}", comment.Id);
        return new CommentDetailedItem
        {
            Id = comment.Id,
            CommentContent = comment.CommentContent,
            CreateTimeUtc = comment.CreateTimeUtc,
            Email = comment.Email,
            IpAddress = comment.IPAddress,
            IsApproved = comment.IsApproved,
            PostTitle = postInfo.Title,
            Username = comment.Username
        };
    }
}

file sealed record CommentPostInfo(string Title, DateTime? PubDateUtc);
