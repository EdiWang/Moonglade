using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Comment;

public record CountCommentsQuery(CommentFilter Filter) : IQuery<int>;

public class CountCommentsQueryHandler(BlogDbContext db) : IQueryHandler<CountCommentsQuery, int>
{
    public Task<int> HandleAsync(CountCommentsQuery request, CancellationToken ct)
    {
        var filter = request.Filter;

        var query = db.Comment.AsNoTracking().ApplyFilters(filter);
        return filter.IsApproved is bool isApproved
            ? query.CountAsync(c => c.IsApproved == isApproved, ct)
            : query.CountAsync(ct);
    }
}
