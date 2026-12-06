#nullable enable

using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Tag;

public record TagPost(Guid Id, string Title, string? PublicRouteLink);

public record ListTagPostsQuery(int TagId) : IQuery<List<TagPost>>;

public class ListTagPostsQueryHandler(BlogDbContext db) : IQueryHandler<ListTagPostsQuery, List<TagPost>>
{
    public Task<List<TagPost>> HandleAsync(ListTagPostsQuery request, CancellationToken ct) =>
        db.PostTag.AsNoTracking()
            .Where(link => link.TagId == request.TagId)
            .OrderBy(link => link.Post.Title)
            .ThenBy(link => link.PostId)
            .Select(link => new TagPost(link.PostId, link.Post.Title,
                !link.Post.IsDeleted && link.Post.PostStatus == PostStatus.Published ? link.Post.RouteLink : null))
            .ToListAsync(ct);
}
