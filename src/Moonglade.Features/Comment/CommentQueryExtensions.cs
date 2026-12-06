using Moonglade.Data.DTO;

namespace Moonglade.Features.Comment;

internal static class CommentQueryExtensions
{
    public static IQueryable<CommentEntity> ApplyFilters(this IQueryable<CommentEntity> query, CommentFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Username))
        {
            query = query.Where(c => c.Username.Contains(filter.Username));
        }

        if (!string.IsNullOrWhiteSpace(filter.Email))
        {
            query = query.Where(c => c.Email.Contains(filter.Email));
        }

        if (!string.IsNullOrWhiteSpace(filter.CommentContent))
        {
            query = query.Where(c => c.CommentContent.Contains(filter.CommentContent));
        }

        if (filter.StartTimeUtc.HasValue)
        {
            query = query.Where(c => c.CreateTimeUtc >= filter.StartTimeUtc.Value);
        }

        if (filter.EndTimeUtc.HasValue)
        {
            query = query.Where(c => c.CreateTimeUtc <= filter.EndTimeUtc.Value);
        }

        if (filter.PostId is Guid postId)
        {
            query = query.Where(c => c.PostId == postId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var keyword = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(c => (c.Username != null && c.Username.ToLower().Contains(keyword)) ||
                                     c.CommentContent.ToLower().Contains(keyword) ||
                                     (c.Post.Title != null && c.Post.Title.ToLower().Contains(keyword)));
        }

        return query;
    }
}
