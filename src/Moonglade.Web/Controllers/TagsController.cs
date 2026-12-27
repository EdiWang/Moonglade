using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.Features.Tag;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

#nullable enable

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class TagsController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<TagsController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpGet("names")]
    public async Task<IActionResult> Names()
    {
        var names = await queryMediator.QueryAsync(new ListTagNamesQuery());
        return Ok(names);
    }

    [HttpGet("list")]
    public async Task<IActionResult> List()
    {
        var list = await queryMediator.QueryAsync(new ListTagsQuery(IncludeAll: true));
        return Ok(list);
    }

    [HttpGet("list/count")]
    public async Task<IActionResult> TagCountList()
    {
        var list = await queryMediator.QueryAsync(new GetTagCountListQuery(IncludeAll: true));
        return Ok(list);
    }

    [HttpGet("{id:int}/posts")]
    public async Task<IActionResult> ListPosts([Range(1, int.MaxValue)] int id, CancellationToken ct)
    {
        var posts = await queryMediator.QueryAsync(new ListTagPostsQuery(id), ct);
        var links = posts.Select(post => new TagPostLink(post.Id, post.Title, Url.Content(
            string.IsNullOrEmpty(post.PublicRouteLink)
                ? $"~/admin/post/preview/{post.Id}"
                : $"~/post/{post.PublicRouteLink}")));
        return Ok(links);
    }

    [HttpDelete("{id:int}/posts/{postId:guid}")]
    public async Task<IActionResult> UnlinkPost([Range(1, int.MaxValue)] int id, Guid postId, CancellationToken ct)
    {
        await CommandMediator.SendAsync(new UnlinkTagPostCommand(id, postId), ct);
        return NoContent();
    }

    [HttpPost]
    public async Task<IActionResult> Create([Required][FromBody] string name)
    {
        if (!BlogTagHelper.IsValidTagName(name)) return Conflict("Invalid tag name.");

        var tag = await CommandMediator.SendAsync(new CreateTagCommand(name.Trim()));

        await LogActivityAsync(
            ActivityEvents.TagCreated,
            tag.DisplayName,
            targetId: tag.Id.ToString(CultureInfo.InvariantCulture));

        return Ok(tag);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([Range(1, int.MaxValue)] int id, [Required][FromBody] string name)
    {
        var oc = await CommandMediator.SendAsync(new UpdateTagCommand(id, name));
        if (oc == OperationCode.ObjectNotFound) return NotFound();

        await LogTagRenameAsync(id, name);
        return NoContent();
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> SaveEdit([Range(1, int.MaxValue)] int id, TagEditRequest request, CancellationToken ct)
    {
        if (request.Name is not null && string.IsNullOrWhiteSpace(request.Name))
        {
            ModelState.AddModelError(nameof(request.Name), "Enter a tag name.");
            return ValidationProblem(ModelState);
        }

        var oc = await CommandMediator.SendAsync(new UpdateTagCommand(id, request.Name, request.PostIdsToUnlink), ct);
        if (oc == OperationCode.ObjectNotFound) return NotFound();

        if (request.Name is { } name) await LogTagRenameAsync(id, name);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([Range(0, int.MaxValue)] int id)
    {
        var oc = await CommandMediator.SendAsync(new DeleteTagCommand(id));
        if (oc == OperationCode.ObjectNotFound) return NotFound();

        await LogActivityAsync(
            ActivityEvents.TagDeleted,
            $"Tag #{id.ToString(CultureInfo.InvariantCulture)}",
            ActivityLogDetails.Create(("TagId", id)),
            targetId: id.ToString(CultureInfo.InvariantCulture));

        return NoContent();
    }

    private Task LogTagRenameAsync(int id, string name) => LogActivityAsync(
        ActivityEvents.TagUpdated,
        name,
        ActivityLogDetails.Create(("TagId", id)),
        targetId: id.ToString(CultureInfo.InvariantCulture));

    public sealed record TagEditRequest([MaxLength(32)] string? Name, [Required] Guid[] PostIdsToUnlink);

    private sealed record TagPostLink(Guid Id, string Title, string Url);
}
