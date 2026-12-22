using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Page;
using Moonglade.Web.Services;

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class PageController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<PageController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpPost]
    [PageWriteConflict]
    public async Task<IActionResult> Create(EditPageRequest model, CancellationToken ct)
    {
        var uid = await CommandMediator.SendAsync(new CreatePageCommand(model), ct);

        await LogActivityAsync(
            ActivityEvents.PageCreated,
            model.Title,
            ActivityLogDetails.Create(
                ("PageId", uid),
                ("Slug", model.Slug),
                ("IsPublished", model.IsPublished)),
            targetId: uid.ToString());

        return Ok(new PageIdResponse(uid));
    }

    [HttpPost("{id:guid}/duplicate")]
    [PageWriteConflict]
    public async Task<IActionResult> Duplicate([NotEmpty] Guid id, CancellationToken ct)
    {
        var copy = await CommandMediator.SendAsync(new DuplicatePageCommand(id), ct);
        if (copy is null) return NotFound();

        await LogActivityAsync(
            ActivityEvents.PageCreated,
            copy.Title,
            ActivityLogDetails.Create(
                ("PageId", copy.Id),
                ("Slug", copy.Slug),
                ("IsPublished", copy.IsPublished)),
            targetId: copy.Id.ToString());

        return Ok(new PageIdResponse(copy.Id));
    }

    [HttpPatch("{id:guid}/properties")]
    [PageWriteConflict]
    public async Task<IActionResult> UpdateProperties([NotEmpty] Guid id, PageProperties properties, CancellationToken ct)
    {
        var page = await CommandMediator.SendAsync(new UpdatePagePropertiesCommand(id, properties), ct);
        if (page is null) return NotFound();

        await LogActivityAsync(ActivityEvents.PageUpdated, page.Title,
            ActivityLogDetails.Create(("PageId", id), ("Slug", page.Slug), ("IsPublished", page.IsPublished)),
            targetId: id.ToString());
        return NoContent();
    }

    [HttpPut("{id:guid}")]
    [PageWriteConflict]
    public async Task<IActionResult> Edit([NotEmpty] Guid id, EditPageRequest model, CancellationToken ct)
    {
        var uid = await CommandMediator.SendAsync(new UpdatePageCommand(id, model), ct);
        if (uid == Guid.Empty) return NotFound();

        await LogActivityAsync(
            ActivityEvents.PageUpdated,
            model.Title,
            ActivityLogDetails.Create(
                ("PageId", uid),
                ("Slug", model.Slug),
                ("IsPublished", model.IsPublished)),
            targetId: uid.ToString());

        return Ok(new PageIdResponse(uid));
    }

    [HttpDelete("{id:guid}")]
    [PageWriteConflict]
    public async Task<IActionResult> Delete([NotEmpty] Guid id, [FromQuery] DateTimeOffset? updatedAt = null)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(id), HttpContext.RequestAborted);
        if (page == null) return NotFound();
        if (Request.Query.ContainsKey("updatedAt") && page.UpdateTimeUtc != updatedAt?.UtcDateTime)
            throw new PageChangedException();

        var command = new DeletePageCommand(id, SoftDelete: true, ActorId: ActivityActor.FromPrincipal(User).AccountId);
        var result = await CommandMediator.SendAsync(command, HttpContext.RequestAborted);
        if (result.DeletedAtUtc is { } stamp) Response.Headers["X-Deleted-At-Utc"] = stamp.ToString("O");

        await LogActivityAsync(
            ActivityEvents.PageDeleted,
            page.Title,
            ActivityLogDetails.Create(
                ("PageId", id),
                ("Slug", page.Slug)),
            targetId: id.ToString());

        return NoContent();
    }

    [HttpGet("segment/list")]
    public async Task<IActionResult> GetPageSegmentList([FromServices] IBlogConfig settings, CancellationToken ct)
    {
        var segments = await queryMediator.QueryAsync(new ListPageSegmentsQuery(), ct);
        var origin = new Uri($"{Request.Scheme}://{Request.Host}/");
        var paths = PageMenuReferences.ByPath(settings.Capture().CustomMenuSettings, origin);
        foreach (var segment in segments)
            segment.MenuPaths = paths[$"/page/{segment.Slug}"].ToArray();
        return Ok(segments);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get([NotEmpty] Guid id, CancellationToken ct)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(id), ct);
        if (page is null || page.IsDeleted) return NotFound();

        StyleSheetEntity css = null;
        if (!string.IsNullOrWhiteSpace(page.CssId))
        {
            css = await queryMediator.QueryAsync(new GetStyleSheetQuery(Guid.Parse(page.CssId), EditorPageId: page.Id), ct);
        }

        var response = new PageDetail
        {
            Id = page.Id,
            Title = page.Title,
            Slug = page.Slug,
            MetaDescription = page.MetaDescription,
            CssContent = css?.CssContent,
            HtmlContent = page.HtmlContent,
            HideSidebar = page.HideSidebar,
            IsPublished = page.IsPublished
        };

        return Ok(response);
    }
}

file sealed record PageIdResponse(Guid PageId);
