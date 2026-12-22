using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Tag;

public record ListTagsQuery(bool IncludeAll = false) : IQuery<List<TagEntity>>;

public class ListTagsQueryHandler(BlogDbContext db) : IQueryHandler<ListTagsQuery, List<TagEntity>>
{
    public Task<List<TagEntity>> HandleAsync(ListTagsQuery request, CancellationToken ct) =>
        (request.IncludeAll ? db.Tag.AsNoTracking() : db.PublicTags()).ToListAsync(ct);
}