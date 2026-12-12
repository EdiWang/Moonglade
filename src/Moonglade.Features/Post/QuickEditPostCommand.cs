using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Moonglade.Utils;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Features.Post;

public record QuickPostChanges(
    int[] CategoryIds = null,
    [MaxLength(10)] string[] Tags = null,
    bool? Featured = null,
    bool? Outdated = null);

public record QuickEditPostCommand(Guid Id, QuickPostChanges Changes) : ICommand<QuickEditStatus>;

public enum QuickEditStatus { Updated, Unchanged, Unavailable, InvalidTags }

public class QuickEditPostCommandHandler(BlogDbContext db, IEventMediator events)
    : ICommandHandler<QuickEditPostCommand, QuickEditStatus>
{
    public async Task<QuickEditStatus> HandleAsync(QuickEditPostCommand request, CancellationToken ct)
    {
        var changes = request.Changes;
        var post = await db.Post.FilterByStatus(PostStatus.Published)
            .Include(p => p.PostCategory).Include(p => p.Tags).AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == request.Id, ct);
        if (post == null) return QuickEditStatus.Unavailable;

        var ids = changes.CategoryIds?.Distinct().ToArray();
        if (ids != null && await db.Category.CountAsync(c => ids.Contains(c.Id), ct) != ids.Length)
            return QuickEditStatus.Unavailable;

        if (changes.Tags != null)
        {
            var names = changes.Tags.Select(name => name?.Trim()).ToArray();
            if (names.Length > 10 || string.Join(",", names).Length > 128 ||
                names.Any(n => !BlogTagHelper.IsValidTagName(n) || n.Length > 32))
                return QuickEditStatus.InvalidTags;

            var normalized = new Dictionary<string, string>();
            var rules = BlogTagHelper.TagNormalizationDictionary;
            foreach (var name in names)
                normalized.TryAdd(BlogTagHelper.NormalizeName(name, rules), name);
            var keys = normalized.Keys.ToArray();
            if (keys.Any(key => key.Length > 32)) return QuickEditStatus.InvalidTags;

            var existing = await db.Tag.Where(t => keys.Contains(t.NormalizedName)).ToListAsync(ct);
            foreach (var tag in post.Tags.Except(existing).ToList()) post.Tags.Remove(tag);
            foreach (var (key, name) in normalized)
            {
                var tag = existing.FirstOrDefault(t => t.NormalizedName == key)
                    ?? new TagEntity { DisplayName = name, NormalizedName = key };
                if (!post.Tags.Contains(tag)) post.Tags.Add(tag);
            }
        }

        if (ids != null)
        {
            foreach (var link in post.PostCategory.Where(pc => !ids.Contains(pc.CategoryId)).ToList())
                post.PostCategory.Remove(link);
            foreach (var id in ids.Except(post.PostCategory.Select(pc => pc.CategoryId)).ToArray())
                post.PostCategory.Add(new PostCategoryEntity { CategoryId = id, PostId = post.Id });
        }

        post.IsFeatured = changes.Featured ?? post.IsFeatured;
        post.IsOutdated = changes.Outdated ?? post.IsOutdated;
        if (!db.ChangeTracker.HasChanges()) return QuickEditStatus.Unchanged;

        post.LastModifiedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        return QuickEditStatus.Updated;
    }
}
