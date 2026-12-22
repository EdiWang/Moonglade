using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.Data.Entities;
using Moonglade.Email;
using Moonglade.Webmention;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Web.Controllers;

[Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
[ApiController]
[Route("api/[controller]")]
public class MentionController(
    IBlogConfig blogConfig,
    IQueryMediator queryMediator,
    IEventMediator eventMediator,
    ICommandMediator commandMediator,
    ILogger<MentionController> logger) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("/webmention")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> ReceiveWebmention(
        [FromForm][Required] string source,
        [FromForm][Required] string target)
    {
        var settings = blogConfig.Capture();
        if (!settings.AdvancedSettings.EnableWebmention) return Forbid();

        var ip = ClientIPHelper.GetClientIP(HttpContext);
        var response = await commandMediator.SendAsync(
            new ReceiveWebmentionCommand(source, target, ip, settings.SEOSettings.CanonicalPrefix),
            HttpContext.RequestAborted);

        if (response.Status == WebmentionStatus.Success)
        {
            await SendMentionEmailAction(response.MentionEntity, settings);
            return Ok("Webmention received and verified.");
        }

        return HandleWebmentionFailure(response.Status);
    }

    private ObjectResult HandleWebmentionFailure(WebmentionStatus status) => status switch
    {
        WebmentionStatus.InvalidWebmentionRequest => BadRequest("Invalid webmention request."),
        WebmentionStatus.ErrorSourceNotContainTargetUri => Conflict("The source URI does not contain a link to the target URI."),
        WebmentionStatus.SpamDetectedFakeNotFound => NotFound("The requested resource was not found."),
        WebmentionStatus.ErrorTargetUriNotExist => Conflict("Cannot retrieve post ID and title for the target URL."),
        WebmentionStatus.ErrorWebmentionAlreadyRegistered => Conflict("Webmention already registered."),
        WebmentionStatus.SourceRateLimitExceeded => StatusCode(StatusCodes.Status429TooManyRequests, "Webmention source rate limit exceeded."),
        WebmentionStatus.GenericError => StatusCode(StatusCodes.Status500InternalServerError, "An internal server error occurred."),
        _ => StatusCode(StatusCodes.Status500InternalServerError, "An unknown error occurred.")
    };

    private async Task SendMentionEmailAction(MentionEntity mention, BlogSettingsSnapshot settings)
    {
        try
        {
            await eventMediator.PublishAsync(
                new MentionEvent(
                    mention.TargetPostTitle,
                    mention.Domain,
                    mention.SourceIp,
                    mention.SourceUrl,
                    mention.SourceTitle)
                { Snapshot = settings },
                cancellationToken: HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to enqueue webmention email notification for mention {MentionId}.", mention.Id);
        }
    }

    [HttpGet("list")]
    public async Task<IActionResult> ListMentions(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string domain = null,
        [FromQuery] string sourceTitle = null,
        [FromQuery] string targetPostTitle = null,
        [FromQuery] DateTime? startTimeUtc = null,
        [FromQuery] DateTime? endTimeUtc = null,
        [FromQuery] string sortBy = null,
        [FromQuery] bool sortDescending = true,
        [FromQuery, MaxLength(256)] string search = null,
        [FromQuery] Guid? postId = null,
        [FromQuery, MaxLength(256)] string website = null,
        [FromQuery, RegularExpression("^(post|website)$")] string groupBy = null)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 10;
        if (pageSize > 100) pageSize = 100;

        var criteria = new ListMentionsQuery(pageSize, pageIndex, domain, sourceTitle, targetPostTitle,
            startTimeUtc, endTimeUtc, sortBy, sortDescending, search, postId, website);
        if (groupBy is not null)
        {
            var (groups, count) = await queryMediator.QueryAsync(
                new ListMentionGroupsQuery(criteria, groupBy == "post", sortBy == "count"), HttpContext.RequestAborted);
            return Ok(new PagedResult<MentionGroup>(groups, pageIndex, pageSize, count));
        }

        var (mentions, totalCount) = await queryMediator.QueryAsync(criteria, HttpContext.RequestAborted);
        return Ok(new PagedResult<MentionRow>(mentions, pageIndex, pageSize, totalCount));
    }

    [HttpDelete]
    public async Task<IActionResult> Delete([FromBody] List<Guid> mentionIds)
    {
        if (mentionIds == null || mentionIds.Count == 0)
        {
            return BadRequest("No mention IDs provided.");
        }

        await commandMediator.SendAsync(new DeleteMentionsCommand(mentionIds));
        return NoContent();
    }

    [HttpDelete("clear")]
    public async Task<IActionResult> Clear()
    {
        await commandMediator.SendAsync(new ClearMentionsCommand());
        return NoContent();
    }
}
