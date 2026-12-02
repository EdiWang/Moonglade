using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading.RateLimiting;

namespace Moonglade.Webmention;

public interface IWebmentionSourceRateLimiter
{
    bool TryAcquire(Uri sourceUri);
}

public class WebmentionSourceRateLimiter(
    IOptionsMonitor<WebmentionSourceRateLimitOptions> options,
    ILogger<WebmentionSourceRateLimiter> logger) : IWebmentionSourceRateLimiter, IDisposable
{
    private readonly PartitionedRateLimiter<SourcePartition> _limiter =
        PartitionedRateLimiter.Create<SourcePartition, SourcePartition>(static partition =>
            RateLimitPartition.GetFixedWindowLimiter(partition, static key => new FixedWindowRateLimiterOptions
            {
                PermitLimit = key.PermitLimit,
                Window = TimeSpan.FromMinutes(key.WindowMinutes),
                QueueLimit = 0,
                AutoReplenishment = false
            }));

    public bool TryAcquire(Uri sourceUri)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled || settings.PermitLimit < 1 || settings.WindowMinutes < 1)
        {
            return true;
        }

        // The framework caches each partition's options, so changed limits use a different partition.
        var partition = new SourcePartition(sourceUri.Host.ToLowerInvariant(), settings.PermitLimit, settings.WindowMinutes);
        using var lease = _limiter.AttemptAcquire(partition);
        if (lease.IsAcquired)
        {
            return true;
        }

        logger.LogWarning(
            "Webmention source rate limit exceeded for source host {SourceHost}. PermitLimit: {PermitLimit}, WindowMinutes: {WindowMinutes}",
            partition.Host,
            partition.PermitLimit,
            partition.WindowMinutes);
        return false;
    }

    public void Dispose() => _limiter.Dispose();

    private readonly record struct SourcePartition(string Host, int PermitLimit, int WindowMinutes);
}
