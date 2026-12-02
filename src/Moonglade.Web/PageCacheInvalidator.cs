namespace Moonglade.Web;

public class PageCacheInvalidator
{
    private long _version;

    public string GetCacheKey(string slug) => $"{Volatile.Read(ref _version)}:{slug}";

    public void Invalidate() => Interlocked.Increment(ref _version);
}
