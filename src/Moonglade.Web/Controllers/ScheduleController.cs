using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.Localization;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Features.Post;
using Moonglade.Web.Commands;
using Moonglade.Web.Services;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Controllers;

public record ScheduleChangeRequest(
    [property: JsonRequired] DateTimeOffset? ExpectedScheduleUtc,
    [property: JsonRequired] DateTimeOffset? ExpectedModifiedUtc,
    DateTime? ScheduledPublishLocalTime = null,
    [MaxLength(128)] string ClientTimeZoneId = null);

[Route("api/[controller]")]
public class ScheduleController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    IStringLocalizer<Program> localizer,
    IBlogConfig config,
    ScheduledPublishWakeUp scheduler,
    ILogger<ScheduleController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpGet("list")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> List()
    {
        var posts = await queryMediator.QueryAsync(new ListPostSegmentByStatusQuery(PostStatus.Scheduled), HttpContext.RequestAborted);
        Response.Headers["X-Scheduler-Enabled"] = config.Capture().AdvancedSettings.EnablePostScheduler ? "true" : "false";
        return Ok(posts);
    }

    [HttpPut("{postId:guid}/{operation:alpha}")]
    [PostWriteConflict]
    public async Task<IActionResult> Change([NotEmpty] Guid postId, [FromRoute] ScheduleAction operation,
        [FromBody] ScheduleChangeRequest request, CancellationToken ct)
    {
        DateTime? newTime = null;
        if (operation == ScheduleAction.Reschedule)
        {
            var resolution = ScheduledPublishTimeResolver.Resolve(request.ScheduledPublishLocalTime, request.ClientTimeZoneId);
            if (!resolution.Succeeded)
                return Problem(statusCode: StatusCodes.Status400BadRequest,
                    detail: localizer[ScheduledPublishValidationMessages.GetMessage(resolution.Status)]);
            newTime = resolution.UtcTime;
        }

        var command = new ChangeScheduleCommand(postId, operation,
            request.ExpectedScheduleUtc?.UtcDateTime, request.ExpectedModifiedUtc?.UtcDateTime, newTime, ActivityActor.FromPrincipal(User).AccountId);
        var result = await CommandMediator.SendAsync(command, ct);
        if (command.DeletedAtUtc is { } stamp) Response.Headers["X-Deleted-At-Utc"] = stamp.ToString("O");
        if (result == ScheduleResult.Conflict)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: localizer["The post changed. Reload the page to see its current state."]);
        if (result == ScheduleResult.InvalidTime)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: localizer["Choose a future publish time."]);
        if (result == ScheduleResult.Unchanged) return NoContent();

        scheduler.WakeUp();
        var eventKey = operation switch
        {
            ScheduleAction.Publish => ActivityEvents.PostPublished,
            ScheduleAction.Cancel => ActivityEvents.PostScheduleCancelled,
            ScheduleAction.Recycle => ActivityEvents.PostDeleted,
            _ => ActivityEvents.PostUpdated
        };
        await LogActivityAsync(eventKey, $"Post #{postId}", ActivityLogDetails.Create(("PostId", postId)),
            targetId: postId.ToString());
        return NoContent();
    }

    [HttpPut("cancel/{postId:guid}")]
    [PostWriteConflict]
    public async Task<IActionResult> Cancel([NotEmpty] Guid postId)
    {
        await CommandMediator.SendAsync(new CancelScheduleCommand(postId));

        await LogActivityAsync(
            ActivityEvents.PostScheduleCancelled,
            $"Post #{postId}",
            ActivityLogDetails.Create(("PostId", postId)),
            targetId: postId.ToString());

        return NoContent();
    }

    [HttpPut("postpone/{postId:guid}")]
    [PostWriteConflict]
    public async Task<IActionResult> Postpone([NotEmpty] Guid postId, [FromQuery][Range(1, 24)] int hours = 24)
    {
        await CommandMediator.SendAsync(new PostponePostCommand(postId, hours));

        await LogActivityAsync(
            ActivityEvents.PostSchedulePostponed,
            $"Post #{postId}",
            ActivityLogDetails.Create(
                ("PostId", postId),
                ("Hours", hours)),
            targetId: postId.ToString());

        return NoContent();
    }
}
