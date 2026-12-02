using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moonglade.Configuration;
using Moonglade.Features.Post;

namespace Moonglade.BackgroundServices;

public class ScheduledPublishService(
    IServiceProvider serviceProvider,
    ILogger<ScheduledPublishService> logger,
    ScheduledPublishWakeUp wakeUp,
    IBlogConfig blogConfig,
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
                var settings = blogConfig.Capture();
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, wakeToken);
                if (!settings.AdvancedSettings.EnablePostScheduler)
                {
                    logger.LogDebug("Scheduled publishing is disabled; waiting for configuration changes.");
                    try
                    {
                        await Task.Delay(MaxWaitInterval, timeProvider, linkedCts.Token);
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                    }
                    continue;
                }

                DateTime? nextScheduleTime = await GetNextScheduledTimeAsync(stoppingToken);
                TimeSpan delay;

                if (nextScheduleTime.HasValue)
                {
                    logger.LogInformation("Next scheduled publish time: {NextScheduleTime}", nextScheduleTime.Value);

                    var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                    // Hit publish time or already past
                    delay = nextScheduleTime.Value > utcNow
                        ? nextScheduleTime.Value - utcNow
                        : TimeSpan.Zero;
                }
                else
                {
                    // no scheduled posts found, set a default delay
                    delay = MaxWaitInterval;

                    logger.LogInformation("No scheduled posts found, waiting for {MaxWaitInterval} before checking again.", MaxWaitInterval.TotalSeconds);
                }

                if (delay > TimeSpan.Zero)
                {
                    logger.LogInformation("Next scheduled publish in {Delay} seconds.", delay.TotalSeconds);
                    try
                    {
                        await Task.Delay(delay, timeProvider, linkedCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        logger.LogWarning("Task.Delay was canceled, checking for wake-up or cancellation.");
                    }
                }

                if (linkedCts.IsCancellationRequested || !blogConfig.Capture().AdvancedSettings.EnablePostScheduler) continue;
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
