using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public sealed class InvalidPostTagsException : Exception;

internal static class PostEntityHelper
{
    // The editor can immediately reuse the returned version for an exact schedule check.
    // Both supported providers round-trip whole microseconds.
    public static DateTime EditorTimestamp(DateTime now, DateTime? previous = null)
    {
        const long unit = TimeSpan.TicksPerMicrosecond;
        var timestamp = now.AddTicks(-(now.Ticks % unit));
        if (previous is { } last && timestamp <= last)
            return new DateTime(last.Ticks - last.Ticks % unit + unit, DateTimeKind.Utc);
        return timestamp;
    }

    public static async Task PublishNowAsync(BlogDbContext db, PostEntity post, DateTime now,
        IEventMediator events, ILogger logger, CancellationToken ct)
    {
        var firstPublication = !post.PubDateUtc.HasValue;
        var previousModifiedUtc = post.LastModifiedUtc;
        PostContentRules.RequirePublishable(post);
        Publish(post, now);
        post.LastModifiedUtc = now;
        if (await SaveWithRoutesAsync(db, [post], ct) == 0) return;

        var publication = new PostPublication(post.Id, post.RouteLink, post.PostContent, firstPublication, previousModifiedUtc);
        await InvalidateCacheAsync(events, logger, post.Id);
        try
        {
            await events.PublishAsync(new PostPublishedEvent(publication), cancellationToken: CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError("Post {PostId} was published, but notification handoff failed. Failure type: {FailureType}",
                publication.PostId, ex.GetType().Name);
        }
    }

    public static async Task SavePostAsync(BlogDbContext db, PostEntity post, IEventMediator events, ILogger logger, CancellationToken ct)
    {
        if (await SaveWithRoutesAsync(db, [post], ct) == 0) return;
        await InvalidateCacheAsync(events, logger, post.Id);
    }

    private static async Task InvalidateCacheAsync(IEventMediator events, ILogger logger, Guid postId)
    {
        try
        {
            await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError("Post {PostId} was saved, but cache invalidation failed. Failure type: {FailureType}",
                postId, ex.GetType().Name);
        }
    }

    public static async Task<int> SaveWithRoutesAsync(BlogDbContext db, IEnumerable<PostEntity> posts, CancellationToken ct)
    {
        // A scheduled republication must keep its address even when a new draft
        // in the same batch requests the same route.
        var routed = posts.Where(p => !p.IsDeleted && p.PubDateUtc.HasValue && !string.IsNullOrEmpty(p.Slug))
            .OrderByDescending(p => db.Entry(p).Property(x => x.RouteLink).OriginalValue != null)
            .ThenBy(p => p.Id).ToArray();
        if (routed.Length == 0) return await db.SaveChangesAsync(ct);

        if (!db.Database.IsRelational() || db.Database.CurrentTransaction != null)
        {
            await ResolveRoutesAsync(db, routed, ct);
            return await db.SaveChangesAsync(ct);
        }

        // Keep the availability check and write together even across publishing workers.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
            await ResolveRoutesAsync(db, routed, token);
            var rows = await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            await transaction.CommitAsync(token);
            db.ChangeTracker.AcceptAllChanges();
            return rows;
        }, ct);
    }

    private static async Task ResolveRoutesAsync(BlogDbContext db, PostEntity[] posts, CancellationToken ct)
    {
        var reserved = db.Post.Where(p => p.PubDateUtc.HasValue);
        var slugs = posts.Select(p => p.Slug.ToLowerInvariant()).Distinct().ToArray();
        var routes = posts.Select(p => UrlHelper.GenerateRouteLink(p.PubDateUtc.Value, p.Slug)).ToArray();
        var existing = await reserved.Where(p => (p.Slug != null && slugs.Contains(p.Slug.ToLower())) ||
                                                 (p.RouteLink != null && routes.Contains(p.RouteLink.ToLower())))
            .Select(p => new PublishedSlug(p.Id, p.PubDateUtc.Value, p.Slug, p.RouteLink)).ToListAsync(ct);
        var ids = posts.Select(p => p.Id).ToHashSet();
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in existing.Where(p => !ids.Contains(p.Id)))
        {
            if (!string.IsNullOrWhiteSpace(row.Slug)) occupied.Add(UrlHelper.GenerateRouteLink(row.Date, row.Slug));
            if (row.Route != null) occupied.Add(row.Route);
        }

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
                     await reserved.AnyAsync(p => p.RouteLink == post.RouteLink && p.Id != post.Id, ct));
        }
    }

    private sealed record PublishedSlug(Guid Id, DateTime Date, string Slug, string Route);

    public static void Recycle(PostEntity post, Guid? accountId, DateTime now)
    {
        if (post.IsDeleted) throw new PostChangedException(post.Id);
        post.ScheduledPublishTimeUtc = null;
        post.IsDeleted = true;
        // Use the same deletion version precision on both providers.
        post.DeletedAtUtc = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        post.DeletedByAccountId = accountId;
    }

    public static void Restore(PostEntity post, DateTime now)
    {
        if (!post.IsDeleted) throw new RecycleBinChangedException();
        post.PostStatus = PostStatus.Draft;
        post.ScheduledPublishTimeUtc = null;
        post.LastModifiedUtc = now;
        post.IsDeleted = false;
        post.DeletedAtUtc = null;
        post.DeletedByAccountId = null;
    }

    public static void ApplySaveAction(PostEntity post, PostEditModel model, DateTime now)
    {
        if (!Enum.IsDefined(model.PostStatus)) throw new ArgumentOutOfRangeException(nameof(model.PostStatus));
        if (post.IsDeleted || model.PostStatus != post.PostStatus) throw new PostChangedException(post.Id);

        if (!Enum.IsDefined(model.Action)) throw new ArgumentOutOfRangeException(nameof(model.Action));
        if (model.Action != PostSaveAction.Save && post.PostStatus != PostStatus.Draft)
            throw new PostChangedException(post.Id);
        if (model.Action == PostSaveAction.Schedule &&
            (model.ScheduledPublishTimeUtc is not { Kind: DateTimeKind.Utc } time || time <= now))
            throw new InvalidScheduleTimeException();

        var draft = post.PostStatus == PostStatus.Draft && post.ScheduledPublishTimeUtc == null &&
                    model.Action == PostSaveAction.Save;
        var slug = model.Slug?.Trim().ToLowerInvariant() ?? "";
        PostContentRules.Validate(model.Title, model.EditorContent, model.ContentType, slug, model.Abstract, draft);

        post.Title = model.Title?.Trim() ?? "";
        post.PostContent = model.EditorContent ?? "";
        post.ContentAbstract = model.Abstract?.Trim() ?? "";
        if (post.PubDateUtc is { } date && (post.Slug != slug || post.RouteLink == null))
            post.RouteLink = slug.Length == 0 ? null : UrlHelper.GenerateRouteLink(date, slug);
        post.Slug = slug;

        if (model.Action == PostSaveAction.Publish) Publish(post, now);
        if (model.Action == PostSaveAction.Schedule) post.ScheduledPublishTimeUtc = model.ScheduledPublishTimeUtc;
    }

    public static void CancelSchedule(PostEntity post, DateTime now)
    {
        post.ScheduledPublishTimeUtc = null;
        post.LastModifiedUtc = now;
    }

    public static void Publish(PostEntity post, DateTime now)
    {
        if (post.IsDeleted || post.PostStatus != PostStatus.Draft) throw new PostChangedException(post.Id);
        post.PostStatus = PostStatus.Published;
        post.ScheduledPublishTimeUtc = null;
        post.PubDateUtc ??= now;
        post.RouteLink ??= UrlHelper.GenerateRouteLink(post.PubDateUtc.Value, post.Slug);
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
