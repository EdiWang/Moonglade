using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Comment;

public record CountCommentStatusesQuery(CommentFilter Filter) : IQuery<CommentStatusCounts>;

public record CommentStatusCounts(int Approved, int Unpublished)
{
    public int All => Approved + Unpublished;
}

public class CountCommentStatusesQueryHandler(BlogDbContext db) : IQueryHandler<CountCommentStatusesQuery, CommentStatusCounts>
{
    public async Task<CommentStatusCounts> HandleAsync(CountCommentStatusesQuery request, CancellationToken ct)
    {
        var counts = await db.Comment.AsNoTracking()
            .ApplyFilters(request.Filter)
            .GroupBy(c => c.IsApproved)
            .Select(g => new StatusCount(g.Key, g.Count()))
            .ToListAsync(ct);

        return new CommentStatusCounts(
            counts.SingleOrDefault(c => c.IsApproved)?.Count ?? 0,
            counts.SingleOrDefault(c => !c.IsApproved)?.Count ?? 0);
    }

    private sealed record StatusCount(bool IsApproved, int Count);
}
