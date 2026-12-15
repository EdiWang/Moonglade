using LiteBus.Queries.Abstractions;
using Moonglade.Data;
using System.Runtime.CompilerServices;

namespace Moonglade.ActivityLog;

public record ExportActivityLogsQuery(string[]? EventKeys, DateTime? StartTimeUtc, DateTime? EndTimeUtc)
    : IStreamQuery<ActivityLogItem>;

public class ExportActivityLogsQueryHandler(BlogDbContext db)
    : IStreamQueryHandler<ExportActivityLogsQuery, ActivityLogItem>
{
    public async IAsyncEnumerable<ActivityLogItem> StreamAsync(
        ExportActivityLogsQuery request, [EnumeratorCancellation] CancellationToken ct)
    {
        var query = ActivityLogQuery.Filter(db, request.EventKeys, request.StartTimeUtc, request.EndTimeUtc);
        // Both providers enable retries, which can buffer an entire query result.
        const int batchSize = 500;
        var batch = await query.Take(batchSize).ToListAsync(ct);
        while (true)
        {
            foreach (var entity in batch)
            {
                ct.ThrowIfCancellationRequested();
                yield return ActivityLogItem.FromEntity(entity);
            }

            if (batch.Count < batchSize) yield break;
            var last = batch[^1];
            batch = await query
                .Where(e => e.EventTimeUtc < last.EventTimeUtc || (e.EventTimeUtc == last.EventTimeUtc && e.Id < last.Id))
                .Take(batchSize)
                .ToListAsync(ct);
        }
    }
}
