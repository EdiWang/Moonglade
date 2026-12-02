namespace Moonglade.Web.Configuration;

public sealed class PageCacheOptions
{
    public int PostCacheMinutes { get; set; }
    public int PagesCacheMinutes { get; set; }
    public int WidgetCacheMinutes { get; set; }

    public TimeSpan PostLifetime => TimeSpan.FromMinutes(PostCacheMinutes);
    public TimeSpan BlogPageLifetime => TimeSpan.FromMinutes(PagesCacheMinutes);
    public TimeSpan WidgetLifetime => TimeSpan.FromMinutes(WidgetCacheMinutes);
}
