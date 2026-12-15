using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moonglade.Features.Post;

namespace Moonglade.BackgroundServices;

public class ScheduledPublishService(
    IServiceProvider serviceProvider,
    ILogger<ScheduledPublishService> logger,
    ScheduledPublishWakeUp wakeUp,
    TimeProvider timeProvider
    ) : BackgroundService
{
    private static readonly TimeSpan MaxWaitInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("ScheduledPublishService started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var wakeToken = wakeUp.GetWakeToken();
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, wakeToken);

                var nextScheduleTime = await GetNextScheduledTimeAsync(stoppingToken);
                var remaining = nextScheduleTime - timeProvider.GetUtcNow().UtcDateTime;
                var recheck = remaining is null || remaining > MaxWaitInterval;
                var delay = recheck ? MaxWaitInterval : remaining.GetValueOrDefault();

                if (delay > TimeSpan.Zero)
                {
                    logger.LogInformation("Next scheduled publish check in {Delay} seconds. Deadline: {NextScheduleTime}.",
                        delay.TotalSeconds, nextScheduleTime);
                    try
                    {
                        await Task.Delay(delay, timeProvider, linkedCts.Token);
                    }
                    catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
                    {
                        continue;
                    }
                }

                if (recheck || linkedCts.IsCancellationRequested) continue;
                await CheckAndPublishPostsAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in ScheduledPublishService.");
                // Pause for a while before retrying to avoid tight loop on errors
                await Task.Delay(TimeSpan.FromSeconds(10), timeProvider, stoppingToken);
            }
        }

        logger.LogInformation("ScheduledPublishService stopped.");
    }

    private async Task<DateTime?> GetNextScheduledTimeAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceProvider.CreateScope();
        var queryMediator = scope.ServiceProvider.GetRequiredService<IQueryMediator>();

        var nextScheduledTime = await queryMediator.QueryAsync(new GetNextScheduledPostTimeQuery(), cancellationToken);
        return nextScheduledTime;
    }

    private async Task CheckAndPublishPostsAsync(CancellationToken cancellationToken)
    {
        // Use 'await using' if your scope implements IAsyncDisposable
        using var scope = serviceProvider.CreateScope();
        var commandMediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();

        int rows = await commandMediator.SendAsync(new PublishScheduledPostCommand(), cancellationToken);

        if (rows > 0)
        {
            logger.LogInformation("Published {Count} scheduled posts", rows);
        }
    }
}
