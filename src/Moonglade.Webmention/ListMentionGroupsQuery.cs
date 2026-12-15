using LiteBus.Queries.Abstractions;
using Moonglade.Data;

namespace Moonglade.Webmention;

public record ListMentionGroupsQuery(ListMentionsQuery Criteria, bool ByPost, bool ByCount)
    : IQuery<(List<MentionGroup> Groups, int TotalCount)>;

public class MentionGroup
{
    public Guid? PostId { get; init; }
    public required string Name { get; init; }
    public int Count { get; init; }
    public int RelatedCount { get; init; }
    public DateTime LatestUtc { get; init; }
}

public class ListMentionGroupsQueryHandler(BlogDbContext db)
    : IQueryHandler<ListMentionGroupsQuery, (List<MentionGroup> Groups, int TotalCount)>
{
    public async Task<(List<MentionGroup> Groups, int TotalCount)> HandleAsync(ListMentionGroupsQuery request, CancellationToken ct)
    {
        var criteria = request.Criteria;
        var mentions = criteria.Filter(db);
        var groups = request.ByPost
            ? mentions.GroupBy(m => m.TargetPostId).Select(g => new MentionGroup
            {
                PostId = g.Key,
                Name = g.OrderByDescending(m => m.PingTimeUtc).ThenBy(m => m.Id).First().TargetPostTitle,
                Count = g.Count(),
                RelatedCount = g.Select(m => m.Domain).Distinct().Count(),
                LatestUtc = g.Max(m => m.PingTimeUtc)
            })
            : mentions.GroupBy(m => m.Domain).Select(g => new MentionGroup
            {
                Name = g.Key,
                Count = g.Count(),
                RelatedCount = g.Select(m => m.TargetPostId).Distinct().Count(),
                LatestUtc = g.Max(m => m.PingTimeUtc)
            });

        var total = await groups.CountAsync(ct);
        var ordered = request.ByCount ? groups.OrderByDescending(g => g.Count) : groups.OrderByDescending(g => g.LatestUtc);
        ordered = request.ByPost ? ordered.ThenBy(g => g.PostId) : ordered.ThenBy(g => g.Name);
        var items = await ordered.Skip((criteria.PageIndex - 1) * criteria.PageSize)
            .Take(criteria.PageSize).ToListAsync(ct);
        return (items, total);
    }
}
