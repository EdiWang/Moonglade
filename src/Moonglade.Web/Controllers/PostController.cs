using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Moonglade.ActivityLog;
using Moonglade.Data.DTO;
using Moonglade.Features.Category;
using Moonglade.Features.Post;
using Moonglade.Web.Commands;
using Moonglade.Web.Models;
using Moonglade.Web.Services;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Controllers;

public record RecycleDraftRequest([property: JsonRequired] DateTimeOffset? ExpectedModifiedUtc);

[Route("api/[controller]")]
public class PostController(
    ICommandMediator commandMediator,
    IQueryMediator queryMediator,
    IBlogConfig blogConfig,
    IStringLocalizer<Program> localizer,
    ILogger<PostController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpGet("list")]
    public async Task<IActionResult> List(
        [FromQuery][Range(1, PostQueryExtensions.MaxPageIndex)] int pageIndex = 1,
        [FromQuery][Range(1, 100)] int pageSize = 4,
        [FromQuery] PostFilter filter = null)
    {
        filter ??= new();
        if (filter.CategoryId is <= 0 || filter.PublishedFrom >= filter.PublishedBefore)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Invalid category or publication range.");

        var offset = (pageIndex - 1) * pageSize;
        var (posts, totalRows) = await queryMediator.QueryAsync(
            new ListPostSegmentQuery(PostStatus.Published, offset, pageSize, filter), HttpContext.RequestAborted);

        return Ok(new PagedResult<PostSegment>(posts, pageIndex, pageSize, totalRows, PostQueryExtensions.MaxPageIndex));
    }

    [HttpGet("quick-open")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> QuickOpen([FromQuery, MaxLength(128)] string search, CancellationToken ct) =>
        Ok(await queryMediator.QueryAsync(new QuickOpenPostsQuery(search), ct));

    [HttpPost("{id:guid}/preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> Preview([NotEmpty] Guid id, CancellationToken ct) =>
        RenderPreview(id, PostListKind.Published, ct);

    [HttpPost("drafts/{id:guid}/preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> DraftPreview([NotEmpty] Guid id, CancellationToken ct) =>
        RenderPreview(id, PostListKind.Draft, ct);

    [HttpPost("scheduled/{id:guid}/preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> ScheduledPreview([NotEmpty] Guid id, CancellationToken ct) =>
        RenderPreview(id, PostListKind.Scheduled, ct);

    [HttpPost("recyclebin/{id:guid}/preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> RecycleBinPreview([NotEmpty] Guid id, CancellationToken ct) =>
        RenderPreview(id, PostListKind.Deleted, ct);

    private async Task<IActionResult> RenderPreview(Guid id, PostListKind kind, CancellationToken ct)
    {
        var post = await queryMediator.QueryAsync(new GetPostByIdQuery(id), ct);
        var matches = kind switch
        {
            PostListKind.Deleted => post is { IsDeleted: true },
            PostListKind.Published => post is { IsDeleted: false, PostStatus: PostStatus.Published },
            PostListKind.Draft => post is { IsDeleted: false, PostStatus: PostStatus.Draft },
            PostListKind.Scheduled => post is { IsDeleted: false, PostStatus: PostStatus.Draft, ScheduledPublishTimeUtc: not null },
            _ => false
        };
        if (!matches) return NotFound();

        return new ViewResult
        {
            ViewName = "/Pages/Shared/_PostPreviewDocument.cshtml",
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), ModelState) { Model = post },
            ContentType = "text/html; charset=utf-8"
        };
    }

    [HttpGet("{id:guid}/metadata")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetMetadata([NotEmpty] Guid id, CancellationToken ct)
    {
        var metadata = await queryMediator.QueryAsync(new GetPostMetadataQuery(id), ct);
        return metadata == null ? NotFound() : Ok(metadata);
    }

    [HttpPatch("{id:guid}/metadata")]
    [PostWriteConflict]
    public async Task<IActionResult> QuickEdit([NotEmpty] Guid id, [FromBody] QuickPostChanges changes, CancellationToken ct)
    {
        var result = await CommandMediator.SendAsync(new QuickEditPostCommand(id, changes), ct);
        if (result == QuickEditStatus.InvalidTags)
            return InvalidTags();
        if (result == QuickEditStatus.Unavailable)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: localizer["A selected post, category or tag is no longer available. Refresh and try again."]);
        if (result == QuickEditStatus.Updated)
            await LogPostActivityAsync(ActivityEvents.PostUpdated, id);

        return NoContent();
    }

    [HttpPost("bulk")]
    [PostWriteConflict]
    public async Task<IActionResult> Bulk([FromBody] BulkPostCommand command, CancellationToken ct)
    {
        var result = await CommandMediator.SendAsync(command with { ActorId = ActivityActor.FromPrincipal(User).AccountId }, ct);
        if (result.Status == BulkPostStatus.Invalid)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Invalid bulk post operation.");
        if (result.Status == BulkPostStatus.Unavailable)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: localizer["A selected post, category or tag is no longer available. Refresh and try again."]);

        var eventKey = command.Action == BulkPostAction.Recycle ? ActivityEvents.PostDeleted : ActivityEvents.PostUpdated;
        foreach (var id in result.ChangedIds)
        {
            await LogPostActivityAsync(eventKey, id);
        }

        return Ok(result.ChangedIds.Length);
    }

    [HttpPost("createoredit")]
    [PostWriteConflict]
    public async Task<IActionResult> CreateOrEdit(PostEditRequest model)
    {
        if (model.Action == PostSaveAction.Schedule)
        {
            var resolution = ScheduledPublishTimeResolver.Resolve(
                model.ScheduledPublishLocalTime,
                model.ClientTimeZoneId);
            if (!resolution.Succeeded)
            {
                var resourceKey = ScheduledPublishValidationMessages.GetMessage(resolution.Status);
                var errorMessage = localizer[resourceKey].Value;
                ModelState.AddModelError(nameof(model.ScheduledPublishLocalTime), errorMessage);
                return ValidationProblem(
                    detail: errorMessage,
                    statusCode: StatusCodes.Status400BadRequest,
                    modelStateDictionary: ModelState);
            }

            model.ScheduledPublishTimeUtc = resolution.UtcTime;
        }
        else
        {
            model.ScheduledPublishTimeUtc = null;
        }

        try
        {
            var result = await CommandMediator.SendAsync(new SavePostCommand(
                model,
                model.LastModifiedUtc?.ToUniversalTime(),
                CreatePostOperationContext()), HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (InvalidScheduleTimeException)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: localizer["Choose a future publish time."]);
        }
        catch (InvalidPostTagsException)
        {
            return InvalidTags();
        }
    }

    [HttpDelete("{postId:guid}/recycle")]
    [PostWriteConflict]
    public Task<IActionResult> Delete([NotEmpty] Guid postId) => RecycleAsync(postId, null);

    [HttpPut("drafts/{postId:guid}/recycle")]
    [PostWriteConflict]
    public Task<IActionResult> RecycleDraft([NotEmpty] Guid postId, [FromBody] RecycleDraftRequest request) =>
        RecycleAsync(postId, new DraftRecycleVersion(request.ExpectedModifiedUtc?.UtcDateTime));

    private async Task<IActionResult> RecycleAsync(Guid postId, DraftRecycleVersion draftVersion)
    {
        var command = new DeletePostCommand(postId, SoftDelete: true, ActorId: ActivityActor.FromPrincipal(User).AccountId)
        {
            DraftVersion = draftVersion
        };
        await CommandMediator.SendAsync(command, HttpContext.RequestAborted);

        await LogPostActivityAsync(ActivityEvents.PostDeleted, postId);

        return NoContent();
    }

    [HttpPut("{postId:guid}/publish")]
    [PostWriteConflict]
    public async Task<IActionResult> Publish([NotEmpty] Guid postId)
    {
        await CommandMediator.SendAsync(new PublishPostCommand(postId), HttpContext.RequestAborted);

        await LogPostActivityAsync(ActivityEvents.PostPublished, postId);

        return NoContent();
    }

    [HttpPut("{postId:guid}/unpublish")]
    [PostWriteConflict]
    public async Task<IActionResult> Unpublish([NotEmpty] Guid postId)
    {
        await CommandMediator.SendAsync(new UnpublishPostCommand(postId), HttpContext.RequestAborted);

        await LogPostActivityAsync(ActivityEvents.PostUnpublished, postId);

        return NoContent();
    }

    [IgnoreAntiforgeryToken]
    [HttpPost("keep-alive")]
    public IActionResult KeepAlive([MaxLength(16)] string nonce)
    {
        return Ok(new
        {
            ServerTime = DateTime.UtcNow,
            Nonce = nonce
        });
    }

    [HttpGet("meta")]
    public async Task<IActionResult> GetMeta([FromServices] IOptions<RequestLocalizationOptions> locOptions, [FromServices] IOwnerProfileReader ownerProfiles)
    {
        var settings = blogConfig.Capture();
        var ct = HttpContext.RequestAborted;
        var cats = await queryMediator.QueryAsync(new ListCategoriesQuery(), ct);

        var response = new PostEditorMeta
        {
            EditorChoice = settings.ContentSettings.DefaultEditor.ToString().ToLowerInvariant(),
            DefaultAuthor = (await ownerProfiles.ReadPresentationAsync(ct)).Name,
            Categories = cats.Select(c => new CategoryBrief
            {
                Id = c.Id,
                DisplayName = c.DisplayName
            }).ToList(),
            Languages = locOptions.Value.SupportedUICultures?
                .Select(c => new LanguageInfo
                {
                    Value = c.Name.ToLower(),
                    NativeName = c.NativeName
                }).ToList()
        };

        return Ok(response);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetPost([NotEmpty] Guid id)
    {
        var post = await queryMediator.QueryAsync(new GetPostByIdQuery(id), HttpContext.RequestAborted);
        if (post == null || post.IsDeleted) return NotFound();

        var response = new PostEditDetail
        {
            PostId = post.Id,
            Title = post.Title,
            Slug = post.Slug,
            Author = post.Author,
            EditorContent = post.PostContent,
            PostStatus = post.PostStatus,
            EnableComment = post.CommentEnabled,
            FeedIncluded = post.IsFeedIncluded,
            Featured = post.IsFeatured,
            IsOutdated = post.IsOutdated,
            ContainsAiAssistedContent = post.ContainsAiAssistedContent,
            LanguageCode = post.ContentLanguageCode,
            ContentAbstract = post.ContentAbstract?.Replace("\u00A0\u2026", string.Empty),
            Keywords = post.Keywords,
            Tags = string.Join(',', post.Tags.Select(t => t.DisplayName)),
            PublishDate = post.PubDateUtc,
            ScheduledPublishTimeUtc = post.ScheduledPublishTimeUtc,
            LastModifiedUtc = post.LastModifiedUtc,
            SelectedCatIds = post.PostCategory.Select(pc => pc.CategoryId).ToArray(),
            ContentType = post.ContentType
        };

        return Ok(response);
    }

    [HttpPost("drafts/word-counts")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DraftWordCounts(
        [FromBody, Required, MinLength(1), MaxLength(24)] Guid[] ids, CancellationToken ct) =>
        Ok(await queryMediator.QueryAsync(new DraftWordCountsQuery(ids), ct));

    [HttpGet("drafts")]
    public async Task<IActionResult> Drafts()
    {
        var posts = await queryMediator.QueryAsync(new ListPostSegmentByStatusQuery(PostListKind.Draft), HttpContext.RequestAborted);

        return Ok(new
        {
            Posts = posts
        });
    }

    private IActionResult InvalidTags() =>
        Problem(statusCode: StatusCodes.Status400BadRequest, detail: localizer["Please provide a valid tag name."]);

    private Task LogPostActivityAsync(string eventKey, Guid postId) =>
        LogActivityAsync(eventKey, $"Post #{postId}", ActivityLogDetails.Create(("PostId", postId)), targetId: postId.ToString());

    private PostOperationContext CreatePostOperationContext()
    {
        var actor = ActivityActor.FromPrincipal(User);
        return new(
            actor.DisplayName,
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            Request.Headers.UserAgent.ToString(),
            UrlHelper.ResolveRootUrl(HttpContext, null, removeTailSlash: true))
        {
            ActorKind = actor.Kind,
            ActorAccountId = actor.AccountId,
            TraceIdentifier = HttpContext.TraceIdentifier
        };
    }
}
