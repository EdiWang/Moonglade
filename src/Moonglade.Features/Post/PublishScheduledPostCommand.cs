using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record PublishScheduledPostCommand : ICommand<int>;

public class PublishScheduledPostCommandHandler(
    BlogDbContext db,
    TimeProvider timeProvider,
    IEventMediator eventMediator,
    ILogger<PublishScheduledPostCommandHandler> logger) :
    ICommandHandler<PublishScheduledPostCommand, int>
{
    public async Task<int> HandleAsync(PublishScheduledPostCommand request, CancellationToken ct)
    {
        var dueCutoffUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime? publicationTime = null;
        List<PostEntity> scheduledPosts;
        HashSet<Guid> firstPublications;
        int rows;
        while (true)
        {
            scheduledPosts = await db.Post
                .ScheduledDrafts()
                .Where(p => p.ScheduledPublishTimeUtc <= dueCutoffUtc)
                .ToListAsync(ct);

            if (scheduledPosts.Count == 0) return 0;

            // Publish valid rows first. If only invalid rows remain, use the worker's error backoff.
            scheduledPosts.RemoveAll(post => !PostContentRules.CanPublish(post));
            if (scheduledPosts.Count == 0) throw new InvalidPostContentException(false);

            publicationTime ??= timeProvider.GetUtcNow().UtcDateTime;
            firstPublications = scheduledPosts.Where(p => !p.PubDateUtc.HasValue).Select(p => p.Id).ToHashSet();
            foreach (var post in scheduledPosts)
            {
                PostEntityHelper.Publish(post, publicationTime.Value);
            }

            try
            {
                rows = await PostEntityHelper.SaveWithRoutesAsync(db, scheduledPosts, ct);
                break;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count > 0 && ex.Entries.All(entry =>
                entry.Entity is PostEntity post && scheduledPosts.Contains(post)))
            {
                // The batch was rolled back. Recheck eligibility using fresh rows.
                foreach (var post in scheduledPosts) db.Entry(post).State = EntityState.Detached;
            }
        }

        if (rows > 0)
        {
            var publications = Array.AsReadOnly(scheduledPosts
                .Select(post => new ScheduledPostPublication(post.Id, post.Title, publicationTime.Value,
                    new PostPublication(post.Id, post.RouteLink, post.PostContent,
                        firstPublications.Contains(post.Id), post.LastModifiedUtc)))
                .ToArray());
            try
            {
                await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
            }
            finally
            {
                // A cache failure after commit must not suppress activity or notifications.
                try
                {
                    await eventMediator.PublishAsync(new ScheduledPostsPublishedEvent(publications), cancellationToken: CancellationToken.None);
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        "Scheduled posts were published, but the publication handoff failed for {PostCount} posts. Failure type: {FailureType}",
                        publications.Count, exception.GetType().Name);
                }
            }
        }

        return rows;
    }
}
