using Moonglade.Configuration;
using Moonglade.Utils;

namespace Moonglade.Web.Rendering;

public static class PostBodyRenderer
{
    public static string Render(string source, string format, ImageSettings images)
    {
        var html = format == "markdown" ? ContentProcessor.MarkdownToPostHtml(source) : source;
        return images.EnableCDNRedirect ? html.ReplaceCDNEndpointToImgTags(images.CDNEndpoint) : html;
    }
}
