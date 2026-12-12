using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Post;

public class ListPostSegmentQuery(PostStatus postStatus, int offset, int pageSize, PostFilter filter = null)
    : IQuery<(List<PostSegment> Posts, int TotalRows)>
{
    public PostStatus PostStatus { get; set; } = postStatus;

    public int Offset { get; set; } = offset;

    public int PageSize { get; set; } = pageSize;

    public PostFilter Filter { get; set; } = filter ?? new();
}

public class ListPostSegmentQueryHandler(BlogDbContext db) :
    IQueryHandler<ListPostSegmentQuery, (List<PostSegment> Posts, int TotalRows)>
{
    public async Task<(List<PostSegment> Posts, int TotalRows)> HandleAsync(ListPostSegmentQuery request, CancellationToken ct)
    {
        if (request.PageSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request),
                $"{nameof(request.PageSize)} can not be less than 1, current value: {request.PageSize}.");
        }

        if (request.Offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request),
                $"{nameof(request.Offset)} can not be less than 0, current value: {request.Offset}.");
        }

        var query = db.Post
            .AsNoTracking()
            .FilterByStatus(request.PostStatus);

        if (!string.IsNullOrWhiteSpace(request.Filter.Title))
        {
            query = query.Where(p => p.Title.Contains(request.Filter.Title));
        }

        if (!string.IsNullOrWhiteSpace(request.Filter.ContentAbstract))
        {
            query = query.Where(p => p.ContentAbstract.Contains(request.Filter.ContentAbstract));
        }

        if (!string.IsNullOrWhiteSpace(request.Filter.Tag))
        {
            query = query.Where(p => p.Tags.Any(t =>
                t.DisplayName.Contains(request.Filter.Tag) ||
                t.NormalizedName.Contains(request.Filter.Tag)));
        }

        if (request.Filter.CategoryId is int categoryId)
            query = query.Where(p => p.PostCategory.Any(pc => pc.CategoryId == categoryId));

        if (request.Filter.Featured is bool featured)
            query = query.Where(p => p.IsFeatured == featured);

        if (request.Filter.Outdated is bool outdated)
            query = query.Where(p => p.IsOutdated == outdated);

        if (request.Filter.PublishedFrom is { } from)
            query = query.Where(p => p.PubDateUtc >= from.UtcDateTime);

        if (request.Filter.PublishedBefore is { } before)
            query = query.Where(p => p.PubDateUtc < before.UtcDateTime);

        var totalRows = await query.CountAsync(ct);
        if (request.Offset >= totalRows) return ([], totalRows);

        var orderedQuery = request.Filter.SortDescending
            ? query.OrderByDescending(p => p.PubDateUtc)
            : query.OrderBy(p => p.PubDateUtc);

        var posts = await orderedQuery
            .ThenBy(p => p.Id)
            .Skip(request.Offset)
            .Take(request.PageSize)
            .AsSplitQuery()
            .SelectToSegment(includeMetadata: true)
            .ToListAsync(ct);

        return (posts, totalRows);
    }
}
