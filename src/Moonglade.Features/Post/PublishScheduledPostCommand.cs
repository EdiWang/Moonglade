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
        List<PostEntity> published;
        List<(Guid PostId, PublicationErrors Reasons)> cancelled;
        HashSet<Guid> firstPublications;
        int rows;
        while (true)
        {
            var scheduledPosts = await db.Post
                .ScheduledDrafts()
                .Where(p => p.ScheduledPublishTimeUtc <= dueCutoffUtc)
                .ToListAsync(ct);

            if (scheduledPosts.Count == 0) return 0;

            publicationTime ??= timeProvider.GetUtcNow().UtcDateTime;
            published = [];
            cancelled = [];
            firstPublications = [];
            foreach (var post in scheduledPosts)
            {
                var errors = PostContentRules.GetPublicationErrors(post);
                if (errors != PublicationErrors.None)
                {
                    PostEntityHelper.CancelSchedule(post, publicationTime.Value);
                    cancelled.Add((post.Id, errors));
                    continue;
                }

                if (!post.PubDateUtc.HasValue) firstPublications.Add(post.Id);
                PostEntityHelper.Publish(post, publicationTime.Value);
                published.Add(post);
            }

            try
            {
                // Save both outcomes together, but only resolve routes for publications.
                rows = await PostEntityHelper.SaveWithRoutesAsync(db, published, ct);
                break;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count > 0 && ex.Entries.All(entry =>
                entry.Entity is PostEntity post && scheduledPosts.Contains(post)))
            {
                // The batch was rolled back. Recheck eligibility using fresh rows.
                foreach (var post in scheduledPosts) db.Entry(post).State = EntityState.Detached;
            }
        }

        if (rows == 0) return 0;
        foreach (var (postId, reasons) in cancelled)
        {
            logger.LogWarning("Cancelled scheduled publication for post {PostId}. Validation failed: {Reasons}",
                postId, reasons);
        }

        var publications = Array.AsReadOnly(published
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
            if (publications.Count > 0)
            {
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

        return published.Count;
    }
}
