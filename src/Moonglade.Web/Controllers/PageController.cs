using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Page;

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class PageController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<PageController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpPost]
    public async Task<IActionResult> Create(EditPageRequest model)
    {
        var uid = await CommandMediator.SendAsync(new CreatePageCommand(model));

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

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Edit([NotEmpty] Guid id, EditPageRequest model)
    {
        var uid = await CommandMediator.SendAsync(new UpdatePageCommand(id, model));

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
    public async Task<IActionResult> Delete([NotEmpty] Guid id)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(id));
        if (page == null) return NotFound();

        await CommandMediator.SendAsync(new DeletePageCommand(id, SoftDelete: true));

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
    public async Task<IActionResult> GetPageSegmentList()
    {
        var segments = await queryMediator.QueryAsync(new ListPageSegmentsQuery());
        return Ok(segments);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get([NotEmpty] Guid id)
    {
        var page = await queryMediator.QueryAsync(new GetPageByIdQuery(id));
        if (page == null) return NotFound();

        StyleSheetEntity css = null;
        if (!string.IsNullOrWhiteSpace(page.CssId))
        {
            css = await queryMediator.QueryAsync(new GetStyleSheetQuery(Guid.Parse(page.CssId)));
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
