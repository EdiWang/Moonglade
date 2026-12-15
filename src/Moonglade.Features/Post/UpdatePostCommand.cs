using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data.DTO;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public record UpdatePostCommand(Guid Id, PostEditModel Payload) : ICommand<PostCommandResult>
{
    public DateTime? ExpectedModifiedUtc { get; init; }
}

public sealed class PostChangedException(Guid postId) : Exception($"Post {postId} changed or is no longer available.");

public class UpdatePostCommandHandler(
    BlogDbContext db,
    ILogger<UpdatePostCommandHandler> logger,
    IEventMediator eventMediator) : ICommandHandler<UpdatePostCommand, PostCommandResult>
{
    public async Task<PostCommandResult> HandleAsync(UpdatePostCommand request, CancellationToken ct)
    {
        var utcNow = DateTime.UtcNow;
        var (postId, postEditModel) = request;
        var post = await db.Post
            .Include(p => p.Tags)
            .Include(p => p.PostCategory)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == postId, ct) ?? throw new PostChangedException(postId);

        // Legacy posts with no format are rendered as HTML.
        var storedFormat = string.IsNullOrEmpty(post.ContentType) ? "html" : post.ContentType;
        if (storedFormat != postEditModel.ContentType) throw new PostChangedException(postId);

        // PostgreSQL stores microseconds, while a save response can retain the final .NET tick.
        if ((post.ScheduledPublishTimeUtc.HasValue || postEditModel.Action == PostSaveAction.Schedule) &&
            post.LastModifiedUtc?.Ticks / 10 != request.ExpectedModifiedUtc?.Ticks / 10)
            throw new PostChangedException(postId);

        var previousModifiedUtc = post.LastModifiedUtc;
        var firstPublication = post.PubDateUtc == null && postEditModel.Action == PostSaveAction.Publish;
        PostEntityHelper.ApplySaveAction(post, postEditModel, utcNow);
        await PostEntityHelper.ResolveAndAssignTagsAsync(post, postEditModel.Tags, db, ct);
        UpdatePostDetails(post, postEditModel, utcNow);
        PostEntityHelper.SetCategories(post, postEditModel.SelectedCatIds);

        await PostEntityHelper.SavePostAsync(db, post, eventMediator, logger, ct);

        logger.LogInformation("Post updated with ID: {PostId}", post.Id);
        return new PostCommandResult
        {
            Id = post.Id,
            Slug = post.Slug,
            RouteLink = post.RouteLink,
            PostContent = post.PostContent,
            PubDateUtc = post.PubDateUtc,
            IsFirstPublication = firstPublication,
            PreviousModifiedUtc = previousModifiedUtc,
            CreateTimeUtc = post.CreateTimeUtc,
            LastModifiedUtc = post.LastModifiedUtc
        };
    }

    private void UpdatePostDetails(PostEntity post, PostEditModel postEditModel, DateTime utcNow)
    {
        post.CommentEnabled = postEditModel.EnableComment;
        post.PostContent = postEditModel.EditorContent;
        post.ContentAbstract = postEditModel.Abstract.Trim();

        post.Author = postEditModel.Author?.Trim();
        var slug = postEditModel.Slug.ToLowerInvariant().Trim();
        if (post.PubDateUtc is { } date && (post.Slug != slug || post.RouteLink == null))
            post.RouteLink = UrlHelper.GenerateRouteLink(date, slug);
        post.Slug = slug;
        post.Title = postEditModel.Title.Trim();
        post.LastModifiedUtc = utcNow;
        post.IsFeedIncluded = postEditModel.FeedIncluded;
        post.ContentLanguageCode = postEditModel.LanguageCode;
        post.IsFeatured = postEditModel.Featured;
        post.IsOutdated = postEditModel.IsOutdated;
        post.ContainsAiAssistedContent = postEditModel.ContainsAiAssistedContent;

        post.Keywords = ContentProcessor.GetKeywords(postEditModel.Keywords);
    }
}
