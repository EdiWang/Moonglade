using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Post;

public record QuickOpenPost(Guid Id, string Title, PostStatus Status, string Slug, DateTime? PubDateUtc, DateTime UpdatedUtc,
    DateTime? ScheduledPublishTimeUtc);

public record QuickOpenPostsQuery(string Search) : IQuery<List<QuickOpenPost>>;

public class QuickOpenPostsQueryHandler(BlogDbContext db) : IQueryHandler<QuickOpenPostsQuery, List<QuickOpenPost>>
{
    public Task<List<QuickOpenPost>> HandleAsync(QuickOpenPostsQuery request, CancellationToken ct)
    {
        var query = db.Post.AsNoTracking().Where(p => !p.IsDeleted);

        foreach (var word in (request.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var term = word.ToLowerInvariant();
            query = query.Where(p => p.Title.ToLower().Contains(term) || p.Slug.ToLower().Contains(term));
        }

        return query.OrderByDescending(p => p.LastModifiedUtc ?? p.CreateTimeUtc)
            .ThenBy(p => p.Id)
            .Take(12)
            .Select(p => new QuickOpenPost(p.Id, p.Title, p.PostStatus, p.Slug, p.PubDateUtc,
                p.LastModifiedUtc ?? p.CreateTimeUtc, p.ScheduledPublishTimeUtc))
            .ToListAsync(ct);
    }
}
