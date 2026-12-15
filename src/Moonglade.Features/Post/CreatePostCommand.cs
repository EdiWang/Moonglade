using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data.DTO;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public record CreatePostCommand(PostEditModel Payload) : ICommand<PostCommandResult>;

public class CreatePostCommandHandler(
        BlogDbContext db,
        ILogger<CreatePostCommandHandler> logger,
        IEventMediator eventMediator)
    : ICommandHandler<CreatePostCommand, PostCommandResult>
{
    public async Task<PostCommandResult> HandleAsync(CreatePostCommand request, CancellationToken ct)
    {
        var abs = request.Payload.Abstract.Trim();

        var utcNow = DateTime.UtcNow;
        var post = new PostEntity
        {
            CommentEnabled = request.Payload.EnableComment,
            Id = Guid.NewGuid(),
            PostContent = request.Payload.EditorContent,
            ContentAbstract = abs,
            CreateTimeUtc = utcNow,
            LastModifiedUtc = utcNow, // Fix draft orders
            Slug = request.Payload.Slug.ToLower().Trim(),
            Author = request.Payload.Author?.Trim(),
            Title = request.Payload.Title.Trim(),
            ContentLanguageCode = request.Payload.LanguageCode,
            IsFeedIncluded = request.Payload.FeedIncluded,
            IsDeleted = false,
            IsFeatured = request.Payload.Featured,
            IsOutdated = request.Payload.IsOutdated,
            ContainsAiAssistedContent = request.Payload.ContainsAiAssistedContent,
            ContentType = request.Payload.ContentType,
        };

        post.Keywords = ContentProcessor.GetKeywords(request.Payload.Keywords);

        PostEntityHelper.ApplySaveAction(post, request.Payload, utcNow);

        PostEntityHelper.SetCategories(post, request.Payload.SelectedCatIds);

        await PostEntityHelper.ResolveAndAssignTagsAsync(post, request.Payload.Tags, db, ct);

        db.Post.Add(post);
        await PostEntityHelper.SavePostAsync(db, post, eventMediator, logger, ct);

        logger.LogInformation("Created post Id: {PostId}, Title: '{PostTitle}'", post.Id, post.Title);
        return new PostCommandResult
        {
            Id = post.Id,
            Slug = post.Slug,
            RouteLink = post.RouteLink,
            PostContent = post.PostContent,
            PubDateUtc = post.PubDateUtc,
            IsFirstPublication = post.PostStatus == PostStatus.Published,
            CreateTimeUtc = post.CreateTimeUtc,
            LastModifiedUtc = post.LastModifiedUtc
        };
    }
}
