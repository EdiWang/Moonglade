using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Comment;

public record ListCommentArticlesQuery(int PageSize, int PageIndex, string Search)
    : IQuery<(List<CommentArticle> Items, int TotalCount)>;

public record CommentArticle(Guid Id, string Title, string Slug, bool IsPublic);

public class ListCommentArticlesQueryHandler(BlogDbContext db)
    : IQueryHandler<ListCommentArticlesQuery, (List<CommentArticle> Items, int TotalCount)>
{
    public async Task<(List<CommentArticle> Items, int TotalCount)> HandleAsync(ListCommentArticlesQuery request, CancellationToken ct)
    {
        var query = db.Post.AsNoTracking().Where(p => p.Comments.Any());
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var keyword = request.Search.Trim().ToLowerInvariant();
            query = query.Where(p => (p.Title != null && p.Title.ToLower().Contains(keyword)) ||
                                     (p.Slug != null && p.Slug.ToLower().Contains(keyword)));
        }

        var totalCount = await query.CountAsync(ct);
        var items = await query.OrderBy(p => p.Title).ThenBy(p => p.Id)
            .Skip((request.PageIndex - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(p => new CommentArticle(p.Id, p.Title, p.Slug,
                !p.IsDeleted && p.PostStatus == PostStatus.Published && !string.IsNullOrWhiteSpace(p.RouteLink)))
            .ToListAsync(ct);
        return (items, totalCount);
    }
}
