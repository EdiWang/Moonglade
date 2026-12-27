using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Tag;

public record ListTopTagsQuery(int Top) : IQuery<List<TagWithCount>>;

public class ListTopTagsQueryHandler(BlogDbContext db) : IQueryHandler<ListTopTagsQuery, List<TagWithCount>>
{
    public Task<List<TagWithCount>> HandleAsync(ListTopTagsQuery request, CancellationToken ct) =>
        db.PublicTagCounts()
            .OrderByDescending(t => t.PostCount)
            .ThenBy(t => t.Id)
            .Take(request.Top)
            .ToListAsync(ct);
}