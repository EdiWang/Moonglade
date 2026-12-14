#nullable enable annotations

using LiteBus.Commands.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moonglade.IndexNow.Client;
using Moonglade.Web.Models;
using Moonglade.Web.Services;
using Moonglade.Webmention;
using System.Text.Json.Serialization;

namespace Moonglade.Web.Commands;

public record PostOperationContext(
    string? ActorDisplayName,
    string IpAddress,
    string UserAgent,
    string RootUrl)
{
    [JsonIgnore]
    public ActivityActorKind ActorKind { get; init; } = ActivityActorKind.Administrator;
    [JsonIgnore]
    public Guid? ActorAccountId { get; init; }
    [JsonIgnore]
    public string? TraceIdentifier { get; init; }
}

public record SavePostCommand(
    PostEditModel Payload,
    DateTimeOffset? PreviousLastModifiedUtc,
    PostOperationContext Context) : ICommand<SavePostResponse>;

public class SavePostCommandHandler(
    IConfiguration configuration,
    ICommandMediator commandMediator,
    IBlogConfig blogConfig,
    ScheduledPublishWakeUp wakeUp,
    ILogger<SavePostCommandHandler> logger,
    CannonService cannonService,
    TimeProvider timeProvider) : ICommandHandler<SavePostCommand, SavePostResponse>
{
    public async Task<SavePostResponse> HandleAsync(SavePostCommand request, CancellationToken ct)
    {
        var settings = blogConfig.Capture();
        var model = request.Payload;
        var isNewPost = model.PostId == Guid.Empty;
        var postTitle = model.Title;

        var wakeScheduledPublisher = PrepareScheduledPost(model);

        var postEntity = isNewPost ?
            await commandMediator.SendAsync(new CreatePostCommand(model), ct) :
            await commandMediator.SendAsync(new UpdatePostCommand(model.PostId, model)
            {
                ExpectedModifiedUtc = request.PreviousLastModifiedUtc?.UtcDateTime
            }, ct);

        if (wakeScheduledPublisher)
        {
            AfterSave(postEntity.Id, "scheduled publisher wake-up", wakeUp.WakeUp);
        }

        var activityEventKey = isNewPost ? ActivityEvents.PostCreated : ActivityEvents.PostUpdated;
        var activityDetails = ActivityLogDetails.Create(
            ("PostId", postEntity.Id),
            ("Slug", postEntity.RouteLink),
            ("PostStatus", model.PostStatus));
        await ActivityLogDispatcher.SendAsync(
            commandMediator,
            logger,
            activityEventKey,
            () => new CreateActivityLogCommand(
                activityEventKey,
                request.Context.ActorKind,
                request.Context.ActorDisplayName,
                TargetId: postEntity.Id.ToString(),
                TargetDisplayName: postTitle,
                Details: activityDetails,
                IpAddress: request.Context.IpAddress,
                UserAgent: request.Context.UserAgent)
            { ActorAccountId = request.Context.ActorAccountId },
            ActivityLogDispatchSource.PostSave,
            traceIdentifier: request.Context.TraceIdentifier,
            ct: CancellationToken.None);

        if (model.PostStatus == PostStatus.Published)
        {
            AfterSave(postEntity.Id, "publication notification handoff", () =>
                ProcessPublishedPost(request.PreviousLastModifiedUtc, postEntity, request.Context, settings.AdvancedSettings));
        }

        return new SavePostResponse(postEntity.Id, postEntity.LastModifiedUtc, postEntity.Slug);
    }

    private void AfterSave(Guid postId, string operation, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            logger.LogError("Post {PostId} was saved, but {Operation} failed. Failure type: {FailureType}",
                postId, operation, ex.GetType().Name);
        }
    }

    private bool PrepareScheduledPost(PostEditModel model)
    {
        if (model.PostStatus != PostStatus.Scheduled)
        {
            model.ScheduledPublishTimeUtc = null;
            return false;
        }

        if (!model.ScheduledPublishTimeUtc.HasValue)
        {
            throw new InvalidOperationException("A scheduled post must have a UTC publish time.");
        }

        if (model.ScheduledPublishTimeUtc < timeProvider.GetUtcNow().UtcDateTime)
        {
            model.PostStatus = PostStatus.Published;
            model.ScheduledPublishTimeUtc = null;
            return false;
        }

        logger.LogInformation("Post scheduled for publish at {ScheduledPublishTimeUtc} UTC.", model.ScheduledPublishTimeUtc);
        return true;
    }

    private void ProcessPublishedPost(DateTimeOffset? lastModifiedUtc, PostCommandResult postEntity, PostOperationContext context, AdvancedSettings settings)
    {
        logger.LogInformation("Trying to Ping URL for post: {PostId}", postEntity.Id);

        var link = GetPostUri(context, postEntity.RouteLink);

        NotifyExternalServices(postEntity.PostContent, link, settings);
        ProcessIndexing(lastModifiedUtc, postEntity.LastModifiedUtc == postEntity.PubDateUtc, link);
    }

    private void NotifyExternalServices(string postContent, Uri link, AdvancedSettings advancedSettings)
    {
        if (advancedSettings.EnableWebmention)
        {
            cannonService.FireAsync<IWebmentionSender>(async sender => await sender.SendWebmentionAsync(link.ToString(), postContent));
        }
    }

    private void ProcessIndexing(DateTimeOffset? lastModifiedUtc, bool isNewPublish, Uri link)
    {
        if (string.IsNullOrWhiteSpace(configuration["IndexNow:ApiKey"])) return;

        bool indexCoolDown = true;
        var minimalIntervalMinutes = int.Parse(configuration["IndexNow:MinimalIntervalMinutes"]!);
        if (lastModifiedUtc.HasValue)
        {
            var lastSavedInterval = timeProvider.GetUtcNow() - lastModifiedUtc.Value;
            indexCoolDown = lastSavedInterval.TotalMinutes > minimalIntervalMinutes;
        }

        if (isNewPublish || indexCoolDown)
        {
            cannonService.FireAsync<IIndexNowClient>(async sender => await sender.SendRequestAsync(link));
        }
    }

    private static Uri GetPostUri(PostOperationContext context, string routeLink)
    {
        var rootUrl = context.RootUrl.EndsWith('/') ? context.RootUrl : $"{context.RootUrl}/";
        return new Uri(new Uri(rootUrl), $"post/{routeLink.ToLower()}");
    }

}
