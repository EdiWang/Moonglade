using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;

namespace Moonglade.Features.Post;

public enum RecycleBinAction { Restore, RestoreDraft, Destroy }

public record BulkRecycleBinCommand(DeletedPostVersion[] Posts, RecycleBinAction Action) : ICommand<BulkRecycleBinResult>;

public record BulkRecycleBinResult(Guid[] ChangedIds, int Skipped, bool ResumedSchedule);

public class BulkRecycleBinCommandHandler(BlogDbContext db, IEventMediator events, TimeProvider clock)
    : ICommandHandler<BulkRecycleBinCommand, BulkRecycleBinResult>
{
    public async Task<BulkRecycleBinResult> HandleAsync(BulkRecycleBinCommand request, CancellationToken ct)
    {
        var expected = request.Posts.ToDictionary(p => p.Id, p => p.DeletedAtUtc);
        var destroy = request.Action == RecycleBinAction.Destroy;
        var mode = request.Action switch
        {
            RecycleBinAction.RestoreDraft => RestoreMode.Draft,
            RecycleBinAction.Restore or RecycleBinAction.Destroy => RestoreMode.Automatic,
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };

        while (expected.Count > 0)
        {
            var ids = expected.Keys.ToArray();
            var posts = await db.Post.Where(p => p.IsDeleted && ids.Contains(p.Id)).ToListAsync(ct);
            posts.RemoveAll(p => p.DeletedAtUtc != expected[p.Id]);
            if (posts.Count == 0) break;

            if (destroy) db.Post.RemoveRange(posts);
            else
            {
                var now = clock.GetUtcNow().UtcDateTime;
                foreach (var post in posts) PostEntityHelper.Restore(post, mode, now);
            }

            try
            {
                await PostEntityHelper.SaveWithRoutesAsync(db, posts, ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                // SaveChanges rolled back. Exclude racing rows before retrying the remaining selection.
                var before = expected.Count;
                foreach (var post in ex.Entries.Select(e => e.Entity).OfType<PostEntity>())
                    expected.Remove(post.Id);
                if (expected.Count == before) throw;
                db.ChangeTracker.Clear();
                continue;
            }

            await events.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
            return new(posts.Select(p => p.Id).ToArray(), request.Posts.Length - posts.Count,
                !destroy && posts.Any(p => p.PostStatus == PostStatus.Scheduled));
        }

        return new([], request.Posts.Length, false);
    }
}
