using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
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
        var query = db.Post.FilterByStatus(PostStatus.Published);
        if (changes.CategoryIds != null) query = query.Include(p => p.PostCategory);
        if (changes.Tags != null) query = query.Include(p => p.Tags);
        var post = await query.AsSplitQuery().SingleOrDefaultAsync(p => p.Id == request.Id, ct);
        if (post == null) return QuickEditStatus.Unavailable;

        var ids = changes.CategoryIds?.Distinct().ToArray();
        if (ids != null && await db.Category.CountAsync(c => ids.Contains(c.Id), ct) != ids.Length)
            return QuickEditStatus.Unavailable;

        if (changes.Tags != null && !await PostEntityHelper.TryAssignTagsAsync(post, changes.Tags, db, ct))
            return QuickEditStatus.InvalidTags;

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
