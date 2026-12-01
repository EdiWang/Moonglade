namespace Moonglade.Web;

public sealed class WidgetCacheInvalidator
{
    private long _version;

    public string CacheKey => $"{Volatile.Read(ref _version)}:widgets";

    public void Invalidate() => Interlocked.Increment(ref _version);
}
