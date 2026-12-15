using LiteBus.Queries.Abstractions;
using Moonglade.Data;
using Moonglade.Data.Entities;

namespace Moonglade.Webmention;

public record ListMentionsQuery(
    int PageSize = 10,
    int PageIndex = 1,
    string? Domain = null,
    string? SourceTitle = null,
    string? TargetPostTitle = null,
    DateTime? StartTimeUtc = null,
    DateTime? EndTimeUtc = null,
    string? SortBy = null,
    bool SortDescending = true,
    string? Search = null,
    Guid? PostId = null,
    string? Website = null) : IQuery<(List<MentionRow> Mentions, int TotalCount)>;

public record MentionRow(Guid Id, string Domain, string SourceUrl, string SourceTitle, string SourceIp,
    Guid TargetPostId, string TargetPostTitle, DateTime PingTimeUtc, string? PublicRoute)
{
    public string DisplayTitle => System.Net.WebUtility.HtmlDecode(SourceTitle);
}

public class ListMentionsQueryHandler(BlogDbContext db) :
    IQueryHandler<ListMentionsQuery, (List<MentionRow> Mentions, int TotalCount)>
{
    public async Task<(List<MentionRow> Mentions, int TotalCount)> HandleAsync(ListMentionsQuery request, CancellationToken ct)
    {
        var query = request.Filter(db);
        var totalCount = await query.CountAsync(ct);

        var skip = (request.PageIndex - 1) * request.PageSize;

        IOrderedQueryable<MentionEntity> orderedQuery = request.SortBy?.ToLowerInvariant() switch
        {
            "sourceurl" => request.SortDescending
                ? query.OrderByDescending(e => e.SourceUrl)
                : query.OrderBy(e => e.SourceUrl),
            "sourcetitle" => request.SortDescending
                ? query.OrderByDescending(e => e.SourceTitle)
                : query.OrderBy(e => e.SourceTitle),
            "targetposttitle" => request.SortDescending
                ? query.OrderByDescending(e => e.TargetPostTitle)
                : query.OrderBy(e => e.TargetPostTitle),
            _ => request.SortDescending
                ? query.OrderByDescending(e => e.PingTimeUtc)
                : query.OrderBy(e => e.PingTimeUtc)
        };

        var entities = await orderedQuery
            .ThenBy(e => e.Id)
            .Skip(skip)
            .Take(request.PageSize)
            .Select(e => new MentionRow(e.Id, e.Domain, e.SourceUrl, e.SourceTitle, e.SourceIp,
                e.TargetPostId, e.TargetPostTitle, e.PingTimeUtc,
                db.Post.Where(p => p.Id == e.TargetPostId && !p.IsDeleted && p.PostStatus == PostStatus.Published)
                    .Select(p => p.RouteLink).FirstOrDefault()))
            .ToListAsync(ct);

        return (entities, totalCount);
    }
}
internal static class MentionFilters
{
    internal static IQueryable<MentionEntity> Filter(this ListMentionsQuery request, BlogDbContext db)
    {
        if (request.PageSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request),
                $"{nameof(request.PageSize)} can not be less than 1, current value: {request.PageSize}.");
        }

        if (request.PageIndex < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request),
                $"{nameof(request.PageIndex)} can not be less than 1, current value: {request.PageIndex}.");
        }

        IQueryable<MentionEntity> query = db.Mention.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Domain))
            query = query.Where(e => e.Domain.Contains(request.Domain));

        if (!string.IsNullOrWhiteSpace(request.SourceTitle))
            query = query.Where(e => e.SourceTitle.Contains(request.SourceTitle));

        if (!string.IsNullOrWhiteSpace(request.TargetPostTitle))
            query = query.Where(e => e.TargetPostTitle.Contains(request.TargetPostTitle));

        if (request.StartTimeUtc.HasValue)
            query = query.Where(e => e.PingTimeUtc >= request.StartTimeUtc.Value);

        if (request.EndTimeUtc.HasValue)
            query = query.Where(e => e.PingTimeUtc <= request.EndTimeUtc.Value);

        if (request.PostId.HasValue)
            query = query.Where(e => e.TargetPostId == request.PostId.Value);

        if (!string.IsNullOrEmpty(request.Website))
            query = query.Where(e => e.Domain == request.Website);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLowerInvariant();
            query = query.Where(e => e.Domain.ToLower().Contains(term) ||
                e.SourceTitle.ToLower().Contains(term) || e.TargetPostTitle.ToLower().Contains(term));
        }

        return query;
    }
}
