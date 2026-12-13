using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

internal static class PostEntityHelper
{
    public static async Task SavePostAsync(BlogDbContext db, PostEntity post, IEventMediator events, ILogger logger, CancellationToken ct)
    {
        if (await db.SaveChangesAsync(ct) == 0) return;

        try
        {
            await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError("Post {PostId} was saved, but cache invalidation failed. Failure type: {FailureType}",
                post.Id, ex.GetType().Name);
        }
    }

    public static void Recycle(PostEntity post, Guid? accountId, DateTime now)
    {
        if (post.IsDeleted) return;
        post.IsDeleted = true;
        // PostgreSQL stores microseconds. Return the same version from both providers.
        post.DeletedAtUtc = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        post.DeletedByAccountId = accountId;
    }

    public static bool Restore(PostEntity post, RestoreMode mode, DateTime now, DateTime? newTimeUtc = null)
    {
        var expired = post.PostStatus == PostStatus.Scheduled && !(post.ScheduledPublishTimeUtc > now);
        if (mode == RestoreMode.Automatic) mode = expired ? RestoreMode.Draft : RestoreMode.Original;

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
                if (newTimeUtc is not { Kind: DateTimeKind.Utc } time || time <= now) return false;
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
        return true;
    }

    public static void SetStatus(
        PostEntity post,
        PostStatus status,
        DateTime? publishDateUtc = null,
        DateTime? scheduledPublishTimeUtc = null)
    {
        if (status is not (PostStatus.Draft or PostStatus.Scheduled or PostStatus.Published))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid post write status.");
        }

        post.PostStatus = status;
        post.PubDateUtc = status == PostStatus.Published ? publishDateUtc : null;
        post.ScheduledPublishTimeUtc = status == PostStatus.Scheduled ? scheduledPublishTimeUtc : null;
        post.RouteLink = status == PostStatus.Published && publishDateUtc.HasValue
            ? UrlHelper.GenerateRouteLink(publishDateUtc.Value, post.Slug)
            : null;
    }

    /// <summary>
    /// Resolves tags from a comma-separated string, creating any that don't exist,
    /// and assigns them to the post. Existing tags on the post are cleared first.
    /// </summary>
    public static async Task ResolveAndAssignTagsAsync(
        PostEntity post,
        string tagString,
        BlogDbContext db,
        ILogger logger,
        CancellationToken ct)
    {
        post.Tags.Clear();

        var tags = string.IsNullOrWhiteSpace(tagString)
            ? []
            : tagString.Split(',');

        foreach (var item in tags)
        {
            if (!BlogTagHelper.IsValidTagName(item)) continue;

            var tag = await db.Tag.FirstOrDefaultAsync(t => t.DisplayName == item, ct)
                      ?? await CreateTagAsync(item, db, logger, ct);

            post.Tags.Add(tag);
        }
    }

    /// <summary>
    /// Sets the categories on a post. Existing categories on the post are cleared first.
    /// </summary>
    public static void SetCategories(PostEntity post, int[] categoryIds)
    {
        post.PostCategory.Clear();

        if (categoryIds is not { Length: > 0 }) return;

        foreach (var id in categoryIds)
        {
            post.PostCategory.Add(new()
            {
                PostId = post.Id,
                CategoryId = id
            });
        }
    }

    private static async Task<TagEntity> CreateTagAsync(
        string name,
        BlogDbContext db,
        ILogger logger,
        CancellationToken ct)
    {
        var newTag = new TagEntity
        {
            DisplayName = name,
            NormalizedName = BlogTagHelper.NormalizeName(name, BlogTagHelper.TagNormalizationDictionary)
        };

        await db.Tag.AddAsync(newTag, ct);
        logger.LogInformation("Created tag: {TagName}", newTag.DisplayName);
        return newTag;
    }
}
