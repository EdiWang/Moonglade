#nullable enable

using Moonglade.BackgroundServices;
using Moonglade.Features.Post;
using Moonglade.IndexNow.Client;
using Moonglade.Webmention;
using System.Globalization;

namespace Moonglade.Web.Services;

public sealed class PostPublicationDispatcher(IConfiguration configuration, CannonService cannonService,
    TimeProvider timeProvider, ILogger<PostPublicationDispatcher> logger)
{
    public void Dispatch(PostPublication post, BlogSettingsSnapshot settings, string? requestRoot)
    {
        var prefix = settings.SEOSettings.CanonicalPrefix;
        var root = string.IsNullOrWhiteSpace(prefix) ? requestRoot : prefix;
        if (!Uri.TryCreate(root?.TrimEnd('/') + "/", UriKind.Absolute, out var site) ||
            site.Scheme is not ("http" or "https") || site.UserInfo.Length != 0 ||
            site.Query.Length != 0 || site.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(post.RouteLink) ||
            !Uri.TryCreate(site, $"post/{post.RouteLink.ToLowerInvariant()}", out var link))
        {
            logger.LogWarning("Skipping notifications for post {PostId}: no valid publication URL. Check SEO CanonicalPrefix.",
                post.PostId);
            return;
        }

        if (settings.AdvancedSettings.EnableWebmention)
        {
            TryDispatch(post.PostId, "Webmention", () =>
                cannonService.FireAsync<IWebmentionSender>(sender => sender.SendWebmentionAsync(link.ToString(), post.PostContent)));
        }

        TryDispatch(post.PostId, "IndexNow", () =>
        {
            if (string.IsNullOrWhiteSpace(configuration["IndexNow:ApiKey"])) return;

            var minutes = int.Parse(configuration["IndexNow:MinimalIntervalMinutes"]!, CultureInfo.InvariantCulture);
            if (!post.IsFirstPublication && post.PreviousModifiedUtc is { } previous &&
                (timeProvider.GetUtcNow().UtcDateTime - previous).TotalMinutes <= minutes) return;

            cannonService.FireAsync<IIndexNowClient>(client => client.SendRequestAsync(link));
        });
    }

    private void TryDispatch(Guid postId, string channel, Action enqueue)
    {
        try
        {
            enqueue();
        }
        catch (Exception ex)
        {
            logger.LogError("Post {PostId} was saved, but {Channel} notification handoff failed. Failure type: {FailureType}",
                postId, channel, ex.GetType().Name);
        }
    }
}
