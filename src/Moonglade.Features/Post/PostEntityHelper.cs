using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public sealed class InvalidPostTagsException : Exception;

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

    public static async Task ResolveAndAssignTagsAsync(PostEntity post, string tags, BlogDbContext db, CancellationToken ct)
    {
        var names = string.IsNullOrWhiteSpace(tags) ? Array.Empty<string>() : tags.Split(',');
        if (!await TryAssignTagsAsync(post, names, db, ct)) throw new InvalidPostTagsException();
    }

    public static async Task<bool> TryAssignTagsAsync(PostEntity post, string[] tags, BlogDbContext db, CancellationToken ct)
    {
        var names = tags.Select(t => t?.Trim()).ToArray();
        if (string.Join(',', names).Length > 128) return false;

        var requested = new Dictionary<string, string>();
        var rules = BlogTagHelper.TagNormalizationDictionary;
        foreach (var name in names)
        {
            if (!BlogTagHelper.IsValidTagName(name) || name.Length > 32) return false;
            var key = BlogTagHelper.NormalizeName(name, rules);
            if (key.Length > 32) return false;
            requested.TryAdd(key, name);
        }

        // Keep existing links even when legacy rows share a normalized name.
        var missing = requested.Keys.Except(post.Tags.Select(t => t.NormalizedName)).ToArray();
        var existing = missing.Length == 0 ? [] : await db.Tag
            .Where(t => missing.Contains(t.NormalizedName))
            .OrderBy(t => t.Id)
            .ToListAsync(ct);

        foreach (var tag in post.Tags.Where(t => !requested.ContainsKey(t.NormalizedName)).ToList())
            post.Tags.Remove(tag);
        foreach (var key in missing)
        {
            var tag = existing.FirstOrDefault(t => t.NormalizedName == key)
                ?? new TagEntity { DisplayName = requested[key], NormalizedName = key };
            post.Tags.Add(tag);
        }
        return true;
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
}
