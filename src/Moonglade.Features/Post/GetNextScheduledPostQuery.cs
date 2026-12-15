using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Post;

public record GetNextScheduledPostTimeQuery : IQuery<DateTime?>;

public class GetNextScheduledPostTimeQueryHandler(BlogDbContext db) :
    IQueryHandler<GetNextScheduledPostTimeQuery, DateTime?>
{
    public async Task<DateTime?> HandleAsync(GetNextScheduledPostTimeQuery request, CancellationToken ct)
    {
        return await db.Post
            .AsNoTracking()
            .ScheduledDrafts()
            .OrderBy(p => p.ScheduledPublishTimeUtc)
            .Select(p => p.ScheduledPublishTimeUtc)
            .FirstOrDefaultAsync(ct);
    }
}
