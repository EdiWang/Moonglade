using Microsoft.EntityFrameworkCore;
using Moonglade.Data.DTO;
using Moonglade.Features.Page;
using System.Globalization;
using System.Xml;

namespace Moonglade.Web.Handlers;

public class SiteMapMapHandler
{
    public static Delegate Handler => Handle;

    public static async Task<IResult> Handle(
        HttpContext httpContext,
        IBlogConfig blogConfig,
        ICacheAside cache,
        PostCacheInvalidator postCacheInvalidator,
        BlogDbContext db)
    {
        var settings = blogConfig.Capture();
        if (!settings.SEOSettings.EnableSiteMap)
        {
            return Results.NotFound();
        }

        var xml = await cache.GetOrCreateAsync(BlogCachePartition.General.ToString(), postCacheInvalidator.GetSiteMapCacheKey(settings), async () =>
        {
            var url = UrlHelper.ResolveRootUrl(httpContext, settings.SEOSettings.CanonicalPrefix, true, true);
            var data = await GetSiteMapData(url, db, httpContext.RequestAborted);
            return data;
        }, TimeSpan.FromHours(1));

        return Results.Text(xml, "text/xml; charset=utf-8");
    }

    private static async Task<string> GetSiteMapData(
        string siteRootUrl,
        BlogDbContext db,
        CancellationToken ct)
    {
        var sb = new StringBuilder();

        var writerSettings = new XmlWriterSettings { Encoding = Encoding.UTF8, Async = true };
        await using (var writer = XmlWriter.Create(sb, writerSettings))
        {
            await writer.WriteStartDocumentAsync();
            writer.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");

            // Posts
            var posts = await db.Post.AsNoTracking()
                .Where(p => p.PostStatus == PostStatus.Published && !p.IsDeleted)
                .Select(p => new SiteMapInfo
                {
                    Slug = p.RouteLink,
                    CreateTimeUtc = p.PubDateUtc.GetValueOrDefault(),
                    UpdateTimeUtc = p.LastModifiedUtc
                })
                .ToListAsync(ct);

            foreach (var item in posts.OrderByDescending(p => p.UpdateTimeUtc))
            {
                var pubDate = item.CreateTimeUtc;

                writer.WriteStartElement("url");
                writer.WriteElementString("loc", $"{siteRootUrl}/post/{item.Slug.ToLower()}");
                writer.WriteElementString("lastmod", pubDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                writer.WriteElementString("changefreq", GetChangeFreq(pubDate, item.UpdateTimeUtc));
                await writer.WriteEndElementAsync();
            }

            // Pages
            var pages = await db.BlogPage.AsNoTracking()
                .PublishedPages()
                .Select(p => new SiteMapInfo
                {
                    Slug = p.Slug,
                    CreateTimeUtc = p.CreateTimeUtc,
                    UpdateTimeUtc = p.UpdateTimeUtc
                })
                .ToListAsync(ct);
            foreach (var page in pages)
            {
                writer.WriteStartElement("url");
                writer.WriteElementString("loc", $"{siteRootUrl}/page/{page.Slug.ToLower()}");
                writer.WriteElementString("lastmod", page.CreateTimeUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                writer.WriteElementString("changefreq", GetChangeFreq(page.CreateTimeUtc, page.UpdateTimeUtc));
                await writer.WriteEndElementAsync();
            }

            // Tag
            writer.WriteStartElement("url");
            writer.WriteElementString("loc", $"{siteRootUrl}/tags");
            writer.WriteElementString("lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteElementString("changefreq", "weekly");
            await writer.WriteEndElementAsync();

            // Archive
            writer.WriteStartElement("url");
            writer.WriteElementString("loc", $"{siteRootUrl}/archive");
            writer.WriteElementString("lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteElementString("changefreq", "monthly");
            await writer.WriteEndElementAsync();

            await writer.WriteEndElementAsync();
        }

        var xml = sb.ToString();
        return xml;
    }

    private static string GetChangeFreq(DateTime pubDate, DateTime? modifyDate)
    {
        if (modifyDate == null || modifyDate == pubDate) return "monthly";

        var lastModifyFromNow = (DateTime.UtcNow - modifyDate.Value).Days;
        switch (lastModifyFromNow)
        {
            case <= 60:
                {
                    var interval = Math.Abs((modifyDate.Value - pubDate).Days);

                    return interval switch
                    {
                        < 7 => "daily",
                        >= 7 and <= 14 => "weekly",
                        > 14 => "monthly"
                    };
                }
            case > 60:
                return "yearly";
        }
    }
}
