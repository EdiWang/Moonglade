using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record AddRequestCountCommand(Guid PostId) : ICommand<int>;

public class AddRequestCountCommandHandler(
    BlogDbContext db,
    TimeProvider timeProvider,
    ILogger<AddRequestCountCommandHandler> logger) : ICommandHandler<AddRequestCountCommand, int>
{
    public async Task<int> HandleAsync(AddRequestCountCommand request, CancellationToken ct)
    {
        var postLock = PostViewLock.For(request.PostId);
        await postLock.WaitAsync(ct);

        try
        {
            var counter = await db.PostView.FindAsync([request.PostId], ct);
            if (counter is null)
            {
                counter = new PostViewEntity
                {
                    PostId = request.PostId,
                    BeginTimeUtc = timeProvider.GetUtcNow().UtcDateTime
                };
                db.PostView.Add(counter);
            }

            counter.RequestCount++;
            await db.SaveChangesAsync(ct);
            return counter.RequestCount;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Failed to add request count for {PostId}", request.PostId);
            return -1;
        }
        finally
        {
            postLock.Release();
        }
    }
}
