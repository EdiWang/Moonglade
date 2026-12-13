using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.Features.Page;
using Moonglade.Features.Post;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Web.Controllers;

[Route("api/post")]
public class RecycleBinController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<RecycleBinController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpGet("list/recyclebin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> List()
    {
        var posts = await queryMediator.QueryAsync(new ListPostSegmentByStatusQuery(PostStatus.Deleted), HttpContext.RequestAborted);
        var pages = await queryMediator.QueryAsync(new ListPageSegmentsQuery(DeletedOnly: true), HttpContext.RequestAborted);

        Response.Headers["X-Recycle-Bin-Version"] = EmptyRecycleBinCommand.Version(posts.Select(p => p.Id));
        return Ok(new RecycleBinListResponse(posts, pages));
    }

    [HttpPost("{postId:guid}/restore")]
    [PostWriteConflict]
    public async Task<IActionResult> Restore([NotEmpty] Guid postId)
    {
        await CommandMediator.SendAsync(new RestorePostCommand(postId), HttpContext.RequestAborted);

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
    public async Task<IActionResult> Delete([NotEmpty] Guid postId)
    {
        await CommandMediator.SendAsync(new DeletePostCommand(postId), HttpContext.RequestAborted);

        await LogActivityAsync(
            ActivityEvents.PostPermanentlyDeleted,
            $"Post #{postId}",
            ActivityLogDetails.Create(("PostId", postId)),
            targetId: postId.ToString());

        return NoContent();
    }

    [HttpPost("page/{pageId:guid}/restore")]
    public async Task<IActionResult> RestorePage([NotEmpty] Guid pageId)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(pageId));
        if (page == null) return NotFound();

        await CommandMediator.SendAsync(new RestorePageCommand(pageId));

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
    public async Task<IActionResult> DeletePage([NotEmpty] Guid pageId)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(pageId));
        if (page == null) return NotFound();

        await CommandMediator.SendAsync(new DeletePageCommand(pageId));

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
    public async Task<IActionResult> ClearPages()
    {
        var slugs = await CommandMediator.SendAsync(new EmptyPageRecycleBinCommand());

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
