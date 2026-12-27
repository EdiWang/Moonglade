using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record AddViewCountCommand(Guid PostId) : ICommand<int>;

public class AddViewCountCommandHandler(
    BlogDbContext db,
    TimeProvider timeProvider,
    ILogger<AddViewCountCommandHandler> logger) : ICommandHandler<AddViewCountCommand, int>
{
    public async Task<int> HandleAsync(AddViewCountCommand request, CancellationToken ct)
    {
        var postLock = PostViewLock.For(request.PostId);
        await postLock.WaitAsync(ct);

        try
        {
            var published = db.Post.FilterByStatus(PostStatus.Published);
            var counter = await db.PostView.SingleOrDefaultAsync(
                v => v.PostId == request.PostId && published.Any(p => p.Id == v.PostId), ct);
            if (counter is null) return 0;

            var todayUtc = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var daily = await db.PostViewDaily.FindAsync([request.PostId, todayUtc], ct);
            if (daily is null)
            {
                daily = new PostViewDailyEntity
                {
                    PostId = request.PostId,
                    ViewDateUtc = todayUtc
                };
                db.PostViewDaily.Add(daily);
            }

            counter.ViewCount++;
            daily.ViewCount++;
            await db.SaveChangesAsync(ct);
            return counter.ViewCount;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Failed to add view count for {PostId}", request.PostId);
            return -1;
        }
        finally
        {
            postLock.Release();
        }
    }
}
