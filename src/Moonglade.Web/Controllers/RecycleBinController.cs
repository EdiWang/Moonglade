using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Localization;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Features.Page;
using Moonglade.Features.Post;
using Moonglade.Web.Commands;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Controllers;

public record RestorePostRequest(
    [Required, EnumDataType(typeof(RestoreMode))] RestoreMode? Mode,
    [property: JsonRequired] DateTimeOffset? ExpectedDeletedAtUtc,
    DateTime? ScheduledPublishLocalTime = null,
    [MaxLength(128)] string ClientTimeZoneId = null);

public record RecycledPostItem(Guid Id, [property: JsonRequired] DateTimeOffset? DeletedAtUtc);

[Route("api/post")]
public class RecycleBinController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    IStringLocalizer<Program> localizer,
    ScheduledPublishWakeUp scheduler,
    ILogger<RecycleBinController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpGet("list/recyclebin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> List()
    {
        var posts = await queryMediator.QueryAsync(new ListPostSegmentByStatusQuery(PostStatus.Deleted), HttpContext.RequestAborted);
        var pages = await queryMediator.QueryAsync(new ListPageSegmentsQuery(DeletedOnly: true), HttpContext.RequestAborted);

        Response.Headers["X-Recycle-Bin-Version"] = EmptyRecycleBinCommand.Version(
            posts.Select(p => new DeletedPostVersion(p.Id, p.DeletedAtUtc)));
        Response.Headers["X-Page-Recycle-Bin-Version"] = EmptyPageRecycleBinCommand.Version(
            pages.Select(p => (p.Id, p.DeletedAtUtc)));
        return Ok(new RecycleBinListResponse(posts, pages));
    }

    [HttpPost("recyclebin/restore")]
    [PostWriteConflict]
    public Task<IActionResult> RestoreSelected([FromBody, Required, MinLength(1), MaxLength(100)] RecycledPostItem[] posts,
        [FromQuery] bool asDraft = false) =>
        ApplySelection(posts, asDraft ? RecycleBinAction.RestoreDraft : RecycleBinAction.Restore);

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpPost("recyclebin/destroy")]
    [PostWriteConflict]
    public Task<IActionResult> DestroySelected([FromBody, Required, MinLength(1), MaxLength(100)] RecycledPostItem[] posts) =>
        ApplySelection(posts, RecycleBinAction.Destroy);

    private async Task<IActionResult> ApplySelection(RecycledPostItem[] posts, RecycleBinAction action)
    {
        if (posts.Any(p => p == null || p.Id == Guid.Empty) || posts.DistinctBy(p => p.Id).Count() != posts.Length)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Invalid recycle bin selection.");

        var versions = posts.Select(p => new DeletedPostVersion(p.Id, p.DeletedAtUtc?.UtcDateTime)).ToArray();
        var result = await CommandMediator.SendAsync(new BulkRecycleBinCommand(versions, action), HttpContext.RequestAborted);
        if (result.ResumedSchedule) scheduler.WakeUp();
        var eventKey = action == RecycleBinAction.Destroy ? ActivityEvents.PostPermanentlyDeleted : ActivityEvents.PostRestored;
        foreach (var id in result.ChangedIds)
            await LogActivityAsync(eventKey, $"Post #{id}", ActivityLogDetails.Create(("PostId", id)), targetId: id.ToString());

        return Ok(result);
    }

    [HttpPost("{postId:guid}/restore")]
    [PostWriteConflict]
    public async Task<IActionResult> Restore([NotEmpty] Guid postId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RestorePostRequest request = null)
    {
        var mode = request?.Mode ?? RestoreMode.Automatic;
        DateTime? time = null;
        if (mode == RestoreMode.Reschedule)
        {
            var resolution = ScheduledPublishTimeResolver.Resolve(request.ScheduledPublishLocalTime, request.ClientTimeZoneId);
            if (!resolution.Succeeded)
                return Problem(statusCode: StatusCodes.Status400BadRequest,
                    detail: localizer[ScheduledPublishValidationMessages.GetMessage(resolution.Status)]);
            time = resolution.UtcTime;
        }

        var status = await CommandMediator.SendAsync(new RestorePostCommand(postId, mode, time,
            request?.ExpectedDeletedAtUtc?.UtcDateTime, request != null), HttpContext.RequestAborted);
        if (status == null)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: localizer["Choose a future publish time."]);
        if (status == PostStatus.Scheduled) scheduler.WakeUp();

        await LogActivityAsync(
            ActivityEvents.PostRestored,
            $"Post #{postId}",
            ActivityLogDetails.Create(("PostId", postId)),
            targetId: postId.ToString());

        return NoContent();
    }

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpDelete("{postId:guid}/destroy")]
    [PostWriteConflict]
    public async Task<IActionResult> Delete([NotEmpty] Guid postId, [FromQuery] DateTimeOffset? deletedAt = null)
    {
        await CommandMediator.SendAsync(new DeletePostCommand(postId, ExpectedDeletion: deletedAt?.UtcDateTime,
            CheckDeletion: Request.Query.ContainsKey("deletedAt")), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.PostPermanentlyDeleted,
            $"Post #{postId}",
            ActivityLogDetails.Create(("PostId", postId)),
            targetId: postId.ToString());

        return NoContent();
    }

    [HttpPost("page/{pageId:guid}/restore")]
    [PageWriteConflict]
    public async Task<IActionResult> RestorePage([NotEmpty] Guid pageId, [FromQuery] DateTimeOffset? deletedAt = null,
        [FromQuery] bool asUnpublished = false)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(pageId), HttpContext.RequestAborted);
        if (page == null) return NotFound();

        await CommandMediator.SendAsync(new RestorePageCommand(pageId, asUnpublished, deletedAt?.UtcDateTime,
            Request.Query.ContainsKey("deletedAt")), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.PageRestored,
            page.Title,
            ActivityLogDetails.Create(
                ("PageId", pageId),
                ("Slug", page.Slug)),
            targetId: pageId.ToString());

        return NoContent();
    }

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpDelete("page/{pageId:guid}/destroy")]
    [PageWriteConflict]
    public async Task<IActionResult> DeletePage([NotEmpty] Guid pageId, [FromQuery] DateTimeOffset? deletedAt = null)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(pageId), HttpContext.RequestAborted);
        if (page == null) return NotFound();

        await CommandMediator.SendAsync(new DeletePageCommand(pageId, ExpectedDeletion: deletedAt?.UtcDateTime,
            CheckDeletion: Request.Query.ContainsKey("deletedAt")), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.PagePermanentlyDeleted,
            page.Title,
            ActivityLogDetails.Create(
                ("PageId", pageId),
                ("Slug", page.Slug)),
            targetId: pageId.ToString());

        return NoContent();
    }

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpDelete("page/recyclebin")]
    [PageWriteConflict]
    public async Task<IActionResult> ClearPages([FromQuery, RegularExpression("^[A-F0-9]{64}$")] string version = null)
    {
        var slugs = await CommandMediator.SendAsync(new EmptyPageRecycleBinCommand(version), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.PageRecycleBinCleared,
            "All deleted pages",
            ActivityLogDetails.Create(("Count", slugs.Length)));

        return NoContent();
    }

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpDelete("recyclebin")]
    [PostWriteConflict]
    public async Task<IActionResult> Clear([FromQuery, RegularExpression("^[A-F0-9]{64}$")] string version = null)
    {
        var guids = await CommandMediator.SendAsync(new EmptyRecycleBinCommand(version), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.RecycleBinCleared,
            "All deleted posts",
            ActivityLogDetails.Create(("Count", guids.Length)));

        return NoContent();
    }
}

file sealed record RecycleBinListResponse(
    IReadOnlyList<Moonglade.Data.DTO.PostSegment> Posts,
    IReadOnlyList<Moonglade.Data.DTO.PageSegment> Pages);
