using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Post;

public record ListPostSegmentByStatusQuery(PostStatus Status) : IQuery<List<PostSegment>>;

public class ListPostSegmentByStatusQueryHandler(BlogDbContext db) : IQueryHandler<ListPostSegmentByStatusQuery, List<PostSegment>>
{
    public async Task<List<PostSegment>> HandleAsync(ListPostSegmentByStatusQuery request, CancellationToken ct)
    {
        var query = db.Post
            .AsNoTracking()
            .FilterByStatus(request.Status);

        if (request.Status is PostStatus.Draft or PostStatus.Scheduled or PostStatus.Deleted)
        {
            return await query.AsSplitQuery().SelectToSegment(includeMetadata: true).ToListAsync(ct);
        }

        return await query.SelectToSegment().ToListAsync(ct);
    }
}
