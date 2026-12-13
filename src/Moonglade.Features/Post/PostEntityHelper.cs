using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public sealed class InvalidPostTagsException : Exception;

internal static class PostEntityHelper
{
    public static async Task SavePostAsync(BlogDbContext db, PostEntity post, IEventMediator events, ILogger logger, CancellationToken ct)
    {
        if (await SaveWithRoutesAsync(db, [post], ct) == 0) return;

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

    public static async Task<int> SaveWithRoutesAsync(BlogDbContext db, IEnumerable<PostEntity> posts, CancellationToken ct)
    {
        var published = posts.Where(p => !p.IsDeleted && p.PostStatus == PostStatus.Published && p.PubDateUtc.HasValue)
            .OrderBy(p => p.Id).ToArray();
        if (published.Length == 0) return await db.SaveChangesAsync(ct);

        if (!db.Database.IsRelational() || db.Database.CurrentTransaction != null)
        {
            await ResolveRoutesAsync(db, published, ct);
            return await db.SaveChangesAsync(ct);
        }

        // Keep the availability check and write together even across publishing workers.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
            await ResolveRoutesAsync(db, published, token);
            var rows = await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            await transaction.CommitAsync(token);
            db.ChangeTracker.AcceptAllChanges();
            return rows;
        }, ct);
    }

    private static async Task ResolveRoutesAsync(BlogDbContext db, PostEntity[] posts, CancellationToken ct)
    {
        var active = db.Post.Where(p => !p.IsDeleted && p.PostStatus == PostStatus.Published && p.PubDateUtc.HasValue);
        var slugs = posts.Select(p => p.Slug).Distinct().ToArray();
        var existing = await active.Where(p => slugs.Contains(p.Slug))
            .Select(p => new PublishedSlug(p.Id, p.PubDateUtc.Value, p.Slug)).ToListAsync(ct);
        var ids = posts.Select(p => p.Id).ToHashSet();
        var occupied = existing.Where(p => !ids.Contains(p.Id))
            .Select(p => UrlHelper.GenerateRouteLink(p.Date, p.Slug)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var post in posts)
        {
            var date = post.PubDateUtc.Value;
            if (occupied.Add(UrlHelper.GenerateRouteLink(date, post.Slug))) continue;

            const int maxPrefixLength = 128 - 9;
            var prefix = post.Slug[..Math.Min(post.Slug.Length, maxPrefixLength)];
            do
            {
                post.Slug = $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";
                post.RouteLink = UrlHelper.GenerateRouteLink(date, post.Slug);
            } while (!occupied.Add(post.RouteLink) ||
                     await active.AnyAsync(p => p.RouteLink == post.RouteLink && p.Id != post.Id, ct));
        }
    }

    private sealed record PublishedSlug(Guid Id, DateTime Date, string Slug);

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
