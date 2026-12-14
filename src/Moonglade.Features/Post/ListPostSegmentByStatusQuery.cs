using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Post;

public enum PostListKind { Draft, Scheduled, Published, Deleted }

public record ListPostSegmentByStatusQuery(PostListKind Kind) : IQuery<List<PostSegment>>;

public class ListPostSegmentByStatusQueryHandler(BlogDbContext db) : IQueryHandler<ListPostSegmentByStatusQuery, List<PostSegment>>
{
    public async Task<List<PostSegment>> HandleAsync(ListPostSegmentByStatusQuery request, CancellationToken ct)
    {
        var postsQuery = db.Post.AsNoTracking();
        var query = request.Kind switch
        {
            PostListKind.Draft => postsQuery.FilterByStatus(PostStatus.Draft),
            PostListKind.Scheduled => postsQuery.ScheduledDrafts(),
            PostListKind.Published => postsQuery.FilterByStatus(PostStatus.Published),
            PostListKind.Deleted => postsQuery.Where(p => p.IsDeleted),
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };

        if (request.Kind == PostListKind.Deleted)
        {
            var posts = await query.AsSplitQuery().SelectToSegment(includeMetadata: true).ToListAsync(ct);
            var names = await db.BlogAccount.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.DisplayName, ct);
            return posts.Select(p => p.DeletedByAccountId is { } id
                ? p with { DeletedByName = names.GetValueOrDefault(id) }
                : p).ToList();
        }

        if (request.Kind is PostListKind.Draft or PostListKind.Scheduled)
        {
            return await query.AsSplitQuery().SelectToSegment(includeMetadata: true).ToListAsync(ct);
        }

        return await query.SelectToSegment().ToListAsync(ct);
    }
}
