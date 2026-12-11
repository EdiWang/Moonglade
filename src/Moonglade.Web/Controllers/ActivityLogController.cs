#nullable enable

using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.Localization;
using Moonglade.ActivityLog;
using Moonglade.Data.Entities;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ActivityLogController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<ActivityLogController> logger,
    IStringLocalizer<Program> localizer) : BlogControllerBase(commandMediator, logger)
{
    [HttpGet("eventtypes")]
    public Task<IActionResult> GetEventTypes()
    {
        var groups = ActivityEvents.All
            .OrderBy(definition => definition.Group, StringComparer.Ordinal)
            .ThenBy(definition => definition.Key, StringComparer.Ordinal)
            .GroupBy(definition => definition.Group)
            .Select(group => new ActivityEventGroup(
                localizer[group.Key].Value,
                group.Select(definition => new ActivityEventOption(definition.Key, localizer[definition.Label].Value)).ToList()))
            .ToList();
        return Task.FromResult<IActionResult>(Ok(groups));
    }

    [HttpGet("list")]
    public async Task<IActionResult> List(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string[]? eventKeys = null,
        [FromQuery] DateTime? startTimeUtc = null,
        [FromQuery] DateTime? endTimeUtc = null)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 10;
        if (pageSize > 100) pageSize = 100;

        ValidateFilters(eventKeys, startTimeUtc, endTimeUtc);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var (logs, totalCount) = await queryMediator.QueryAsync(
            new ListActivityLogsQuery(pageSize, pageIndex, eventKeys, startTimeUtc, endTimeUtc), HttpContext.RequestAborted);

        var items = logs.Select(log => new ActivityLogListItem(
            log.Id, log.EventKey, log.EventTimeUtc, log.ActorKind, Actor(log, localizer), Summary(log, localizer))).ToList();
        return Ok(new PagedResult<ActivityLogListItem>(items, pageIndex, pageSize, totalCount));
    }

    [HttpGet("export")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Export(
        [FromQuery] string[]? eventKeys = null,
        [FromQuery] DateTime? startTimeUtc = null,
        [FromQuery] DateTime? endTimeUtc = null)
    {
        ValidateFilters(eventKeys, startTimeUtc, endTimeUtc);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var ct = HttpContext.RequestAborted;
        var logs = queryMediator.StreamAsync(new ExportActivityLogsQuery(eventKeys, startTimeUtc, endTimeUtc), ct);
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = "attachment; filename=activity-logs.csv";
        await using var writer = new StreamWriter(Response.Body, Encoding.UTF8, leaveOpen: true) { NewLine = "\r\n" };
        await writer.WriteLineAsync("ID,Time (UTC),Actor,Activity,Event Key,Actor Type,Account ID,Target,Target ID,IP Address,User Agent,Details".AsMemory(), ct);
        await foreach (var log in logs)
        {
            var row = string.Join(',',
                log.Id.ToString(CultureInfo.InvariantCulture), log.EventTimeUtc.ToString("O", CultureInfo.InvariantCulture),
                CsvField(Actor(log)), CsvField(Summary(log)), log.EventKey, log.ActorKind.ToString(),
                log.ActorAccountId?.ToString(), CsvField(log.TargetDisplayName), CsvField(log.TargetId),
                CsvField(log.IpAddress), CsvField(log.UserAgent), CsvField(JsonSerializer.Serialize(log.Details)));
            await writer.WriteLineAsync(row.AsMemory(), ct);
        }
        return new EmptyResult();
    }

    private static string CsvField(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        // Quoting alone does not prevent spreadsheets from evaluating formulas.
        var text = value.AsSpan().TrimStart();
        if (text is ['=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠', ..] || value[0] is '\t' or '\r' or '\n')
            value = "'" + value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private void ValidateFilters(string[]? eventKeys, DateTime? startTimeUtc, DateTime? endTimeUtc)
    {
        if (Request.Query.ContainsKey("eventTypes"))
        {
            ModelState.AddModelError("eventTypes", "Use eventKeys to filter activity events.");
        }
        if (eventKeys?.Any(key => !ActivityEvents.IsSupported(key)) == true)
        {
            ModelState.AddModelError(nameof(eventKeys), "Unsupported activity event key.");
        }
        if (startTimeUtc > endTimeUtc)
        {
            ModelState.AddModelError(nameof(endTimeUtc), "End time must not precede start time.");
        }
    }

    [HttpGet("{id:long}/metadata")]
    public async Task<IActionResult> GetMetadata([NotEmpty] long id)
    {
        var log = await queryMediator.QueryAsync(new GetMetaDataByActivityLogIdQuery(id));

        if (log == null) return NotFound();

        var changes = log.SettingChanges?.Select(change => new ActivityLogDetailChange(
            change.Key, localizer[DetailLabel(change.Key)].Value, change.OldValue, change.NewValue)).ToList();
        return Ok(new ActivityLogDetail(
            log.Id, log.EventKey, localizer[ActivityEvents.Get(log.EventKey).Label].Value,
            log.EventTimeUtc, log.ActorKind, Actor(log, localizer),
            log.TargetId, log.TargetDisplayName, log.IpAddress, log.UserAgent,
            log.Details.Where(field => field.Key != ActivityLogSettingChange.DetailsKey)
                .Select(field => new ActivityLogDetailField(
                    field.Key, localizer[DetailLabel(field.Key)].Value, field.Value)).ToList(),
            changes) { ActorAccountId = log.ActorAccountId });
    }

    [HttpDelete("clear")]
    public async Task<IActionResult> Clear()
    {
        var deletedCount = await CommandMediator.SendAsync(new ClearActivityLogsCommand());

        await LogActivityAsync(
            ActivityEvents.ActivityLogsCleared,
            null,
            ActivityLogDetails.Create(("DeletedCount", deletedCount)));

        return NoContent();
    }

    private static string Actor(ActivityLogItem log, IStringLocalizer? localizer = null)
    {
        if (log.ActorKind != ActivityActorKind.System && !string.IsNullOrWhiteSpace(log.ActorDisplayName))
            return log.ActorDisplayName;
        var kind = log.ActorKind.ToString();
        return localizer?[kind].Value ?? kind;
    }

    private static string Summary(ActivityLogItem log, IStringLocalizer? localizer = null)
    {
        var definition = ActivityEvents.Get(log.EventKey);
        var label = localizer?[definition.Label].Value ?? definition.Label;
        if (definition.SettingKeys is not null) return label;

        var target = string.IsNullOrWhiteSpace(log.TargetDisplayName) ? log.TargetId : log.TargetDisplayName;
        return string.IsNullOrWhiteSpace(target) ? label : $"{label}: {target}";
    }

    private static string DetailLabel(string key) => key switch
    {
        "PostId" => "Post ID",
        "PageId" => "Page ID",
        "CategoryId" or "Id" => "Category ID",
        "CommentId" => "Comment ID",
        "CommentIds" => "Comment IDs",
        "TagId" => "Tag ID",
        "ThemeId" => "Theme ID",
        "WidgetId" => "Widget ID",
        "FileId" => "File ID",
        "Slug" => "Slug",
        "PostStatus" => "Post status",
        "Hours" => "Hours",
        "Count" => "Count",
        "DeletedCount" => "Deleted count",
        "WidgetType" => "Widget Type",
        "AccentColor" => "Accent Color",
        "FileName" => "File Name",
        "OldFileName" => "Previous file name",
        "FileSize" => "File size",
        "ContentType" => "Content Type",
        "ImageSize" => "Image dimensions",
        "SkipWatermark" => "Skip watermark",
        "SiteTitle" => "Site title",
        "LogoText" => "Logo text",
        "SideBarOption" => "Side bar display",
        "WidgetsProfile" => "Profile",
        "HotTagAmount" => "How many tags to show on sidebar",
        "WidgetsCategoryList" => "Categories",
        "WidgetsSubscriptionButtons" => "Subscription buttons",
        "UseGravatarAsProfilePicture" => "Use my Gravatar as profile picture",
        "DefaultLanguageCode" => "Default language",
        "UseDublinCoreMetaData" => "Use Dublin Core Metadata",
        "DefaultEditor" => "Default editor",
        "PostListPageSize" => "Post list page size",
        "PostTitleAlignment" => "Post title alignment",
        "ShowCalloutSection" => "Show call-out section",
        "ShowPostFooter" => "Show customize footer on each post",
        "DocumentOutline" => "Show post outline as side navigation",
        "EnableViewCount" => "Enable view count",
        "MaximumPageNumbersToDisplay" => "Maximum page numbers to display in pagination",
        "CommentProvider" => "Comment provider",
        "CommentOrder" => "Comments display order",
        "EnableComments" => "Enable comments",
        "EnableGravatar" => "Enable Gravatar in comment list",
        "EnableMarkdownLinks" => "Enable Markdown links in comments and replies",
        "RequireCommentReview" => "Require comment review",
        "CloseCommentAfterDays" => "Automatically close comments on posts older than x days",
        "EnableWordFilter" => "Enable word filter",
        "WordFilterMode" => "Word filter mode",
        "EnableCommentSectionOnMobile" => "Show comment section on mobile screens",
        "EnableEmailSending" => "Enable email sending",
        "SendEmailOnCommentReply" => "Send email on comment reply",
        "SendEmailOnNewComment" => "Send email on new comment",
        "FeedItemCount" => "Feed items",
        "UseFullContent" => "Use full blog post content instead of abstract",
        "EnableSubscription" => "Enable subscription",
        "FeedType" => "Feed type",
        "EnableCDNRedirect" => "Enable CDN redirect",
        "IsWatermarkEnabled" => "Enable watermark",
        "KeepOriginImage" => "Keep origin image",
        "WatermarkFontSize" => "Font size",
        "WatermarkColorA" => "Watermark opacity",
        "WatermarkSkipPixel" => "Watermark skip pixel threshold",
        "EnableWebmention" => "Enable Webmention",
        "EnableOpenSearch" => "Enable OpenSearch",
        "EnableFoaf" => "Enable FOAF",
        "EnableOpml" => "Enable OPML",
        "EnableSiteMap" => "Enable Site Map",
        "EnablePostScheduler" => "Enable Post Scheduler",
        "WarnPostExternalLink" => "Show warning when clicking external links in posts",
        "WarnCommentExternalLink" => "Show warning when clicking external links in comments",
        "EnableJsonLdBlogPosting" => "Enable JSON-LD BlogPosting",
        "EnableCustomCss" => "Enable Custom CSS",
        "IsEnabled" => "Enabled",
        "IsPublished" => "Published",
        "Username" => "Username",
        _ => throw new InvalidDataException("Activity detail label is not defined.")
    };
}

public sealed record ActivityEventGroup(string Label, IReadOnlyList<ActivityEventOption> Items);
public sealed record ActivityEventOption(string Key, string Label);
public sealed record ActivityLogListItem(long Id, string EventKey, DateTime EventTimeUtc, ActivityActorKind ActorKind, string Actor, string Summary);
public sealed record ActivityLogDetail(
    long Id, string EventKey, string Heading, DateTime EventTimeUtc, ActivityActorKind ActorKind, string Actor,
    string? TargetId, string? TargetDisplayName, string? IpAddress, string? UserAgent, IReadOnlyList<ActivityLogDetailField> Fields,
    IReadOnlyList<ActivityLogDetailChange>? Changes = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ActorAccountId { get; init; }
}
public sealed record ActivityLogDetailField(string Key, string Label, JsonElement Value);
public sealed record ActivityLogDetailChange(string Key, string Label, JsonElement OldValue, JsonElement NewValue);
