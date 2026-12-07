using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.RateLimiting;
using Moonglade.ActivityLog;
using Moonglade.Data.DTO;
using Moonglade.Email;
using Moonglade.Moderation;
using Moonglade.Web.Services;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class CommentController(
        ICommandMediator commandMediator,
        IQueryMediator queryMediator,
        IModeratorService moderator,
        IBlogConfig blogConfig,
        CommentSubmissionGuard submissionGuard,
        IEventMediator eventMediator,
        ILogger<CommentController> logger) : ContentControllerBase(commandMediator, logger)
{
    [HttpPost("{postId:guid}")]
    [AllowAnonymous]
    [EnableRateLimiting(CommentRateLimitPolicy.PolicyName)]
    public async Task<IActionResult> Create([NotEmpty] Guid postId, CommentRequest request)
    {
        var settings = blogConfig.Capture();
        if (!settings.CommentSettings.EnableComments)
        {
            return Forbid();
        }

        // Early validation checks
        var validationResult = ValidateCommentRequest(request);
        if (validationResult != null) return validationResult;

        if (submissionGuard.ShouldReject(request.Source))
        {
            ModelState.AddModelError(nameof(CommentRequest.Source), "Invalid comment submission.");
            return ValidationProblem(ModelState);
        }

        // Apply word filtering
        var filterResult = ApplyWordFiltering(request, settings.CommentSettings);
        if (filterResult != null) return filterResult;

        var ip = ClientIPHelper.GetClientIP(HttpContext);
        var item = await CommandMediator.SendAsync(new CreateCommentCommand(postId, request, ip) { Snapshot = settings });

        if (item == null)
        {
            ModelState.AddModelError(nameof(postId), "Comment is closed for this post.");
            return ValidationProblem(ModelState);
        }

        // Send email notification
        if (settings.NotificationSettings.SendEmailOnNewComment)
        {
            try
            {
                await eventMediator.PublishAsync(
                    new CommentEvent(
                        item.Username,
                        item.Email,
                        item.IpAddress,
                        item.PostTitle,
                        item.CommentContent)
                    { Snapshot = settings },
                    cancellationToken: HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to enqueue new comment email notification for comment {CommentId}.", item.Id);
            }
        }

        return Ok(new CommentCreateResponse(
            settings.CommentSettings.RequireCommentReview,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    [HttpPut("{commentId:guid}/approval/toggle")]
    public async Task<IActionResult> Approval([NotEmpty] Guid commentId, [FromQuery] bool? isApproved = null)
    {
        var details = ActivityLogDetails.Create(("CommentId", commentId));
        var targetId = commentId.ToString();
        var targetName = $"Comment #{commentId}";
        if (isApproved is bool target)
        {
            var activity = ActivityLogDispatcher.CreateForRequest(
                HttpContext, ActivityEvents.CommentApprovalToggled, targetName, details, targetId);
            var outcome = await CommandMediator.SendAsync(
                new SetCommentApprovalCommand(commentId, target, activity), HttpContext.RequestAborted);
            return outcome == CommentApprovalOutcome.NotFound
                ? NotFound($"Comment with ID {commentId} not found.")
                : Ok(commentId);
        }

        try
        {
            await CommandMediator.SendAsync(new ToggleApprovalCommand([commentId]), HttpContext.RequestAborted);
            await LogActivityAsync(ActivityEvents.CommentApprovalToggled, targetName, details, targetId);
            return Ok(commentId);
        }
        catch (ArgumentException)
        {
            return NotFound($"Comment with ID {commentId} not found.");
        }
    }

    [HttpDelete]
    public async Task<IActionResult> Delete([FromBody][MinLength(1)] Guid[] commentIds)
    {
        try
        {
            await CommandMediator.SendAsync(new DeleteCommentsCommand(commentIds), HttpContext.RequestAborted);

            await LogActivityAsync(
                ActivityEvents.CommentDeleted,
                $"{commentIds.Length} comment(s)",
                ActivityLogDetails.Create(("CommentIds", commentIds)));

            return Ok(commentIds);
        }
        catch (ArgumentException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("list")]
    public async Task<IActionResult> List(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 5,
        [FromQuery] CommentFilter filter = null,
        [FromQuery] bool articleLookup = false,
        [FromQuery] string articleSearch = null)
    {
        filter ??= new();
        var useInbox = filter.UseInbox;
        if ((useInbox || articleLookup) && (pageIndex < 1 || pageSize is < 1 or > 100 || ((long)pageIndex - 1) * pageSize > int.MaxValue))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Invalid comment inbox pagination.");
        }

        var ct = HttpContext.RequestAborted;
        if (articleLookup)
        {
            var (articles, totalCount) = await queryMediator.QueryAsync(new ListCommentArticlesQuery(pageSize, pageIndex, articleSearch), ct);
            return Ok(new PagedResult<CommentArticle>(articles, pageIndex, pageSize, totalCount));
        }

        var settings = blogConfig.Capture();
        var comments = await queryMediator.QueryAsync(new ListCommentsQuery(pageSize, pageIndex, filter), ct);

        // Convert markdown to HTML for display
        var enableLinks = settings.CommentSettings.EnableMarkdownLinks;
        var commentsWithHtml = comments.Select(c => new CommentListItem(
            c.Id,
            c.Username,
            c.Email,
            c.CreateTimeUtc,
            ContentProcessor.MarkdownToCommentHtml(c.CommentContent, enableLinks),
            c.IpAddress,
            c.PostTitle,
            c.IsApproved,
            c.Replies.Select(r => new CommentReplyListItem(
                r.ReplyTimeUtc,
                r.ReplyContent,
                ContentProcessor.MarkdownToCommentHtml(r.ReplyContent, enableLinks))).ToList())
        {
            PostId = useInbox ? c.PostId : null,
            PostUrl = useInbox && !string.IsNullOrWhiteSpace(c.PublicPostRoute)
                ? HttpContext.Request.PathBase.Add(new PathString($"/post/{c.PublicPostRoute}")).ToUriComponent()
                : null
        }).ToList();

        if (useInbox)
        {
            var statusCounts = await queryMediator.QueryAsync(new CountCommentStatusesQuery(filter), ct);
            var visibleCount = filter.IsApproved switch
            {
                true => statusCounts.Approved,
                false => statusCounts.Unpublished,
                null => statusCounts.All
            };
            return Ok(new CommentInboxResult(commentsWithHtml, pageIndex, pageSize, visibleCount, statusCounts));
        }

        var count = await queryMediator.QueryAsync(new CountCommentsQuery(filter), ct);
        return Ok(new PagedResult<CommentListItem>(commentsWithHtml, pageIndex, pageSize, count));
    }

    [HttpPost("{commentId:guid}/reply")]
    public async Task<IActionResult> Reply(
        [NotEmpty] Guid commentId,
        [Required][FromBody] string replyContent,
        [FromQuery] Guid? replyId = null)
    {
        var settings = blogConfig.Capture();
        if (string.IsNullOrWhiteSpace(replyContent))
        {
            return BadRequest("Reply content cannot be empty.");
        }

        if (!settings.CommentSettings.EnableComments)
            return Forbid();

        if (replyId == Guid.Empty)
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The reply ID must be a non-empty GUID.");

        // Complete an accepted submission and its post-commit effects even if the client disconnects.
        var result = await CommandMediator.SendAsync(
            new ReplyCommentCommand(commentId, replyContent, replyId) { Snapshot = settings });
        switch (result.Outcome)
        {
            case ReplyCommentOutcome.NotFound:
                return NotFound($"Comment with ID {commentId} not found.");
            case ReplyCommentOutcome.NotApproved:
                return Problem(statusCode: StatusCodes.Status409Conflict, detail: "Approve this comment before replying.");
            case ReplyCommentOutcome.ReplyIdConflict:
                return Problem(statusCode: StatusCodes.Status409Conflict, detail: "The reply ID is already in use.");
            case ReplyCommentOutcome.AlreadySaved:
                return Ok(result.Reply);
        }

        var reply = result.Reply;
        await LogActivityAsync(
            ActivityEvents.CommentReplied,
            reply.Title,
            ActivityLogDetails.Create(("CommentId", commentId)),
            targetId: commentId.ToString());

        if (settings.NotificationSettings.SendEmailOnCommentReply && !string.IsNullOrWhiteSpace(reply.Email))
        {
            try
            {
                var postLink = UrlHelper.GetPostUrl(HttpContext, reply.RouteLink);
                await eventMediator.PublishAsync(
                    new CommentReplyEvent(reply.Email, reply.CommentContent, reply.Title, reply.ReplyContentHtml, postLink)
                    { Snapshot = settings },
                    cancellationToken: CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to enqueue comment reply email notification for comment {CommentId}.", commentId);
            }
        }

        return Ok(reply);
    }

    #region Private Methods

    private IActionResult ValidateCommentRequest(CommentRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Email) && !Helper.IsValidEmailAddress(request.Email))
        {
            ModelState.AddModelError(nameof(request.Email), "Invalid email address.");
            return ValidationProblem(ModelState);
        }

        return null;
    }

    private IActionResult ApplyWordFiltering(CommentRequest request, CommentSettings commentSettings)
    {
        if (!commentSettings.EnableWordFilter || commentSettings.RequireCommentReview)
        {
            return null;
        }

        switch (commentSettings.WordFilterMode)
        {
            case WordFilterMode.Mask:
                request.Username = moderator.Mask(request.Username, commentSettings.WordFilterKeywords);
                request.Content = moderator.Mask(request.Content, commentSettings.WordFilterKeywords);
                break;

            case WordFilterMode.Block:
                if (moderator.Detect([request.Username, request.Content], commentSettings.WordFilterKeywords))
                {
                    ModelState.AddModelError(nameof(request.Content), "Your comment contains inappropriate content.");
                    return ValidationProblem(ModelState);
                }
                break;
        }

        return null;
    }

    #endregion
}

// Keep the timestamp in the response for older comment clients.
file sealed record CommentCreateResponse(bool RequireCommentReview, long FormRenderedUtc);

file sealed record CommentListItem(
    Guid Id,
    string Username,
    string Email,
    DateTime CreateTimeUtc,
    string CommentContent,
    string IpAddress,
    string PostTitle,
    bool IsApproved,
    IReadOnlyList<CommentReplyListItem> Replies)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PostId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string PostUrl { get; init; }
}

file sealed class CommentInboxResult(
    IEnumerable<CommentListItem> items, int pageIndex, int pageSize, int totalItemCount, CommentStatusCounts statusCounts)
    : PagedResult<CommentListItem>(items, pageIndex, pageSize, totalItemCount)
{
    public CommentStatusCounts StatusCounts { get; } = statusCounts;
}

file sealed record CommentReplyListItem(
    DateTime ReplyTimeUtc,
    string ReplyContent,
    string ReplyContentHtml);
