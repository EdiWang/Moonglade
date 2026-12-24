using Edi.AspNetCore.Utils;
using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Utils;
using System.Globalization;

namespace Moonglade.Webmention;

public record ReceiveWebmentionCommand(string Source, string Target, string RemoteIp, string? CanonicalPrefix)
    : ICommand<WebmentionResponse>;

public class ReceiveWebmentionCommandHandler(
    ILogger<ReceiveWebmentionCommandHandler> logger,
    IMentionSourceInspector sourceInspector,
    IWebmentionSourceRateLimiter sourceRateLimiter,
    IPublicHttpUrlValidator publicUrlValidator,
    BlogDbContext db
    ) : ICommandHandler<ReceiveWebmentionCommand, WebmentionResponse>
{
    public async Task<WebmentionResponse> HandleAsync(ReceiveWebmentionCommand request, CancellationToken ct)
    {
        try
        {
            if (!Uri.TryCreate(request.Source, UriKind.Absolute, out var sourceUri) ||
                sourceUri.Scheme is not ("http" or "https"))
            {
                logger.LogWarning("Invalid Webmention source URL.");
                return WebmentionResponse.InvalidWebmentionRequest;
            }

            if (!Uri.TryCreate(request.Target, UriKind.Absolute, out var targetUri) ||
                GetTargetRoute(request.CanonicalPrefix, targetUri) is not { } routeLink)
            {
                logger.LogWarning("Webmention target does not match a post URL under the configured canonical prefix.");
                return WebmentionResponse.InvalidWebmentionRequest;
            }

            if (!await publicUrlValidator.IsPublicHttpUrlAsync(sourceUri, ct))
            {
                logger.LogWarning("Blocked webmention from unsafe source URI: {SourceUri}", sourceUri);
                return WebmentionResponse.InvalidWebmentionRequest;
            }

            if (!sourceRateLimiter.TryAcquire(sourceUri))
            {
                return WebmentionResponse.SourceRateLimitExceeded;
            }

            var sourceUrl = sourceUri.ToString();
            var targetUrl = targetUri.ToString();
            var (postId, postTitle) = await FindTargetPostAsync(routeLink, targetUrl, ct);
            if (postId == Guid.Empty)
            {
                return WebmentionResponse.ErrorTargetUriNotExist;
            }

            logger.LogInformation("Processing Webmention from: {SourceUrl} ({RemoteIp}) to {TargetUrl}", sourceUrl, request.RemoteIp, targetUrl);
            var mentionRequest = await sourceInspector.ExamineSourceAsync(sourceUrl, targetUrl);
            if (mentionRequest is null)
            {
                return WebmentionResponse.InvalidWebmentionRequest;
            }

            var validationResponse = ValidateMentionRequest(mentionRequest);
            if (validationResponse is not null)
            {
                return validationResponse;
            }

            if (await IsDuplicateMentionAsync(postId, mentionRequest.SourceUrl, request.RemoteIp, ct))
            {
                return WebmentionResponse.ErrorWebmentionAlreadyRegistered;
            }

            var mention = await CreateMentionAsync(sourceUrl, mentionRequest.Title, postId, postTitle, request.RemoteIp, ct);

            return new(WebmentionStatus.Success)
            {
                MentionEntity = mention
            };
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error processing Webmention request.");
            return WebmentionResponse.GenericError;
        }
    }

    private static string? GetTargetRoute(string? canonicalPrefix, Uri target)
    {
        if (!Uri.TryCreate(canonicalPrefix, UriKind.Absolute, out var site) ||
            site.Scheme is not ("http" or "https") || !site.IsWellFormedOriginalString() ||
            site.UserInfo.Length != 0 || site.Query.Length != 0 || site.Fragment.Length != 0 ||
            target.Scheme != site.Scheme || target.Port != site.Port || target.UserInfo.Length != 0 ||
            !string.Equals(target.IdnHost, site.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var prefix = site.AbsolutePath.TrimEnd('/');
        const string postSegment = "/post/";
        if (!target.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal) ||
            !target.AbsolutePath.AsSpan(prefix.Length).StartsWith(postSegment, StringComparison.OrdinalIgnoreCase))
            return null;

        var route = target.AbsolutePath[(prefix.Length + postSegment.Length)..];
        if (route.EndsWith('/')) route = route[..^1];
        var separator = route.LastIndexOf('/');
        if (separator < 0 || !DateOnly.TryParseExact(route.AsSpan(0, separator), "yyyy/M/d",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date.Year < 1900)
        {
            return null;
        }

        var slug = route[(separator + 1)..];
        if (slug.Length is 0 or > 128 || slug[0] == '-' || slug.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            return null;

        return UrlHelper.GenerateRouteLink(date.ToDateTime(TimeOnly.MinValue), slug.ToLowerInvariant());
    }

    private WebmentionResponse? ValidateMentionRequest(MentionRequest mentionRequest)
    {
        if (!mentionRequest.SourceHasTarget)
        {
            logger.LogError("Webmention error: The source URI does not contain a link to the target URI.");
            return WebmentionResponse.ErrorSourceNotContainTargetUri;
        }

        if (mentionRequest.ContainsHtml)
        {
            logger.LogWarning("Spam detected on current Webmention...");
            return WebmentionResponse.SpamDetectedFakeNotFound;
        }

        return null;
    }

    private async Task<(Guid PostId, string PostTitle)> FindTargetPostAsync(string routeLink, string targetUrl, CancellationToken ct)
    {
        var result = await db.Post
            .AsNoTracking()
            .Where(p => p.RouteLink == routeLink && p.PostStatus == PostStatus.Published && !p.IsDeleted)
            .Select(p => new WebmentionTargetPost(p.Id, p.Title))
            .FirstOrDefaultAsync(ct);

        if (result is null)
        {
            logger.LogError("Can not get post id and title for url '{TargetUrl}'", targetUrl);
            return (Guid.Empty, string.Empty);
        }

        logger.LogInformation("Post '{PostId}:{PostTitle}' is found for ping.", result.Id, result.Title);
        return (result.Id, result.Title);
    }

    private async Task<bool> IsDuplicateMentionAsync(Guid postId, string sourceUrl, string remoteIp, CancellationToken ct)
    {
        return await db.Mention.AnyAsync(
            p => p.TargetPostId == postId && p.SourceUrl == sourceUrl && p.SourceIp == remoteIp, ct);
    }

    private async Task<MentionEntity> CreateMentionAsync(string sourceUrl, string sourceTitle, Guid postId, string postTitle, string remoteIp, CancellationToken ct)
    {
        logger.LogInformation("Adding received Webmention...");

        var uri = new Uri(sourceUrl);
        var mention = new MentionEntity
        {
            Id = Guid.NewGuid(),
            PingTimeUtc = DateTime.UtcNow,
            Domain = uri.Host,
            SourceUrl = sourceUrl,
            SourceTitle = sourceTitle,
            TargetPostId = postId,
            TargetPostTitle = postTitle,
            SourceIp = remoteIp
        };

        await db.Mention.AddAsync(mention, ct);
        await db.SaveChangesAsync(ct);
        return mention;
    }
}

file sealed record WebmentionTargetPost(Guid Id, string Title);
