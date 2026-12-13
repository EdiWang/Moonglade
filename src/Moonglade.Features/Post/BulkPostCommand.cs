using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Features.Post;

public enum BulkPostAction
{
    AddCategories,
    RemoveCategories,
    AddTags,
    RemoveTags,
    Recycle
}

public record BulkPostCommand(
    [Required, MinLength(1), MaxLength(100)] Guid[] PostIds,
    [Required, EnumDataType(typeof(BulkPostAction))] BulkPostAction? Action,
    [MaxLength(100)] int[] TargetIds = null) : ICommand<BulkPostResult>
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? ActorId { get; init; }
}

public enum BulkPostStatus { Success, Invalid, Unavailable }

public record BulkPostResult(BulkPostStatus Status, Guid[] ChangedIds, DateTime? DeletedAtUtc = null);

public class BulkPostCommandHandler(BlogDbContext db, IEventMediator events)
    : ICommandHandler<BulkPostCommand, BulkPostResult>
{
    public async Task<BulkPostResult> HandleAsync(BulkPostCommand request, CancellationToken ct)
    {
        var targets = request.TargetIds?.Distinct().ToArray() ?? [];
        var action = request.Action;
        var categories = action is BulkPostAction.AddCategories or BulkPostAction.RemoveCategories;
        var tags = action is BulkPostAction.AddTags or BulkPostAction.RemoveTags;
        var validTargets = action == BulkPostAction.Recycle
            ? targets.Length == 0
            : (categories || tags) && targets.Length > 0 && targets.All(id => id > 0);
        if (!validTargets || request.PostIds.Contains(Guid.Empty))
            return new(BulkPostStatus.Invalid, []);

        var ids = request.PostIds.Distinct().ToArray();
        var add = action is BulkPostAction.AddCategories or BulkPostAction.AddTags;

        bool InBatch(object entity) => entity switch
        {
            PostEntity post => ids.Contains(post.Id),
            PostCategoryEntity link => categories && ids.Contains(link.PostId),
            PostTagEntity link => tags && ids.Contains(link.PostId),
            _ => false
        };

        // Re-read the current associations after a competing write. Never replay editor content.
        for (var attempt = 0; ; attempt++)
        {
            var query = db.Post.FilterByStatus(PostStatus.Published).Where(p => ids.Contains(p.Id));
            if (categories) query = query.Include(p => p.PostCategory);
            if (tags) query = query.Include(p => p.Tags);

            var posts = await query.ToListAsync(ct);
            if (posts.Count != ids.Length) return new(BulkPostStatus.Unavailable, []);

            if (categories && await db.Category.CountAsync(c => targets.Contains(c.Id), ct) != targets.Length)
                return new(BulkPostStatus.Unavailable, []);

            var selectedTags = tags ? await db.Tag.Where(t => targets.Contains(t.Id)).ToListAsync(ct) : [];
            if (tags && selectedTags.Count != targets.Length) return new(BulkPostStatus.Unavailable, []);

            var changed = new List<Guid>();
            var now = DateTime.UtcNow;
            foreach (var post in posts)
            {
                if (action == BulkPostAction.Recycle)
                {
                    PostEntityHelper.Recycle(post, request.ActorId, now);
                }
                else
                {
                    var before = post.PostCategory.Count + post.Tags.Count;
                    if (categories)
                    {
                        foreach (var id in targets)
                        {
                            var link = post.PostCategory.FirstOrDefault(pc => pc.CategoryId == id);
                            if (add && link == null)
                                post.PostCategory.Add(new PostCategoryEntity { PostId = post.Id, CategoryId = id });
                            else if (!add && link != null)
                                post.PostCategory.Remove(link);
                        }
                    }
                    else
                    {
                        foreach (var tag in selectedTags)
                        {
                            if (add) post.Tags.Add(tag);
                            else post.Tags.Remove(tag);
                        }
                    }

                    if (before == post.PostCategory.Count + post.Tags.Count) continue;
                    post.LastModifiedUtc = now;
                }
                changed.Add(post.Id);
            }

            if (changed.Count == 0) return new(BulkPostStatus.Success, []);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < 2 && ex.Entries.Count > 0 &&
                ex.Entries.All(entry => InBatch(entry.Entity)))
            {
                foreach (var entry in db.ChangeTracker.Entries().Where(entry => InBatch(entry.Entity)).ToArray())
                    entry.State = EntityState.Detached;
                continue;
            }

            await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
            return new(BulkPostStatus.Success, changed.ToArray(), action == BulkPostAction.Recycle ? posts[0].DeletedAtUtc : null);
        }
    }
}
