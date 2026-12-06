using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Comment;

public record ListCommentsQuery(int PageSize, int PageIndex, CommentFilter Filter) : IQuery<List<CommentDetailedItem>>;

public class ListCommentsQueryHandler(BlogDbContext db) : IQueryHandler<ListCommentsQuery, List<CommentDetailedItem>>
{
    public Task<List<CommentDetailedItem>> HandleAsync(ListCommentsQuery request, CancellationToken ct)
    {
        if (request.PageSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request),
                $"{nameof(request.PageSize)} can not be less than 1, current value: {request.PageSize}.");
        }

        var startRow = (request.PageIndex - 1) * request.PageSize;
        var filter = request.Filter;
        var useInbox = filter.UseInbox;

        var query = db.Comment.AsNoTracking().ApplyFilters(filter);
        if (filter.IsApproved is bool isApproved)
        {
            query = query.Where(c => c.IsApproved == isApproved);
        }

        var orderedQuery = filter.SortDescending
            ? query.OrderByDescending(c => c.CreateTimeUtc)
            : query.OrderBy(c => c.CreateTimeUtc);
        if (useInbox)
        {
            orderedQuery = orderedQuery.ThenBy(c => c.Id);
        }

        return orderedQuery
            .Skip(startRow)
            .Take(request.PageSize)
            .Select(c => new CommentDetailedItem
            {
                Id = c.Id,
                CommentContent = c.CommentContent,
                CreateTimeUtc = c.CreateTimeUtc,
                Email = c.Email,
                IpAddress = c.IPAddress,
                Username = c.Username,
                IsApproved = c.IsApproved,
                PostId = c.PostId,
                PostTitle = c.Post.Title,
                PublicPostRoute = useInbox && c.Post.PostStatus == PostStatus.Published && !c.Post.IsDeleted
                    ? c.Post.RouteLink
                    : null,
                Replies = c.Replies.Select(cr => new CommentReplyDigest
                {
                    ReplyContent = cr.ReplyContent,
                    ReplyTimeUtc = cr.CreateTimeUtc
                }).ToList()
            })
            .ToListAsync(ct);
    }
}
