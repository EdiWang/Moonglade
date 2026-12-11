using LiteBus.Queries.Abstractions;
using Moonglade.Data;
using Moonglade.Data.Entities;

namespace Moonglade.ActivityLog;

public record ListActivityLogsQuery(
    int PageSize = 10,
    int PageIndex = 1,
    string[]? EventKeys = null,
    DateTime? StartTimeUtc = null,
    DateTime? EndTimeUtc = null) : IQuery<(List<ActivityLogItem> Logs, int TotalCount)>;

public class ListActivityLogsQueryHandler(BlogDbContext db)
    : IQueryHandler<ListActivityLogsQuery, (List<ActivityLogItem> Logs, int TotalCount)>
{
    public async Task<(List<ActivityLogItem> Logs, int TotalCount)> HandleAsync(ListActivityLogsQuery request, CancellationToken ct)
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

        var query = ActivityLogQuery.Filter(db, request.EventKeys, request.StartTimeUtc, request.EndTimeUtc);
        var totalCount = await query.CountAsync(ct);
        var skip = (request.PageIndex - 1) * request.PageSize;
        var entities = await query.Skip(skip).Take(request.PageSize).ToListAsync(ct);

        return (entities.Select(ActivityLogItem.FromEntity).ToList(), totalCount);
    }
}

internal static class ActivityLogQuery
{
    internal static IOrderedQueryable<ActivityLogEntity> Filter(
        BlogDbContext db, string[]? eventKeys, DateTime? startTimeUtc, DateTime? endTimeUtc)
    {
        if (eventKeys?.Any(key => !ActivityEvents.IsSupported(key)) == true)
        {
            throw new ArgumentException("Unsupported activity event filter.", nameof(eventKeys));
        }

        IQueryable<ActivityLogEntity> query = db.ActivityLog.AsNoTracking();

        if (eventKeys is { Length: > 0 })
        {
            query = query.Where(e => eventKeys.Contains(e.EventKey));
        }

        if (startTimeUtc.HasValue)
        {
            query = query.Where(e => e.EventTimeUtc >= startTimeUtc.Value);
        }

        if (endTimeUtc.HasValue)
        {
            query = query.Where(e => e.EventTimeUtc <= endTimeUtc.Value);
        }

        return query.OrderByDescending(e => e.EventTimeUtc).ThenByDescending(e => e.Id);
    }
}
