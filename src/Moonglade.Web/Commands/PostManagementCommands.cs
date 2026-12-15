#nullable enable annotations

using LiteBus.Commands.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moonglade.Web.Models;
using Moonglade.Web.Services;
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
    ICommandMediator commandMediator,
    IBlogConfig blogConfig,
    ScheduledPublishWakeUp wakeUp,
    ILogger<SavePostCommandHandler> logger,
    PostPublicationDispatcher dispatcher,
    TimeProvider timeProvider) : ICommandHandler<SavePostCommand, SavePostResponse>
{
    public async Task<SavePostResponse> HandleAsync(SavePostCommand request, CancellationToken ct)
    {
        var settings = blogConfig.Capture();
        var model = request.Payload;
        var isNewPost = model.PostId == Guid.Empty;
        var postTitle = model.Title;

        var publishing = model.Action == PostSaveAction.Publish;
        var status = publishing ? PostStatus.Published : model.PostStatus;
        if (model.Action == PostSaveAction.Schedule &&
            !(model.ScheduledPublishTimeUtc > timeProvider.GetUtcNow().UtcDateTime))
            throw new InvalidScheduleTimeException();

        var postEntity = isNewPost ?
            await commandMediator.SendAsync(new CreatePostCommand(model), ct) :
            await commandMediator.SendAsync(new UpdatePostCommand(model.PostId, model)
            {
                ExpectedModifiedUtc = request.PreviousLastModifiedUtc?.UtcDateTime
            }, ct);

        if (model.Action == PostSaveAction.Schedule)
        {
            AfterSave(postEntity.Id, "scheduled publisher wake-up", wakeUp.WakeUp);
        }

        var activityEventKey = isNewPost ? ActivityEvents.PostCreated : ActivityEvents.PostUpdated;
        var activityDetails = ActivityLogDetails.Create(
            ("PostId", postEntity.Id),
            ("Slug", postEntity.RouteLink),
            ("PostStatus", status));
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

        if (status == PostStatus.Published)
        {
            AfterSave(postEntity.Id, "publication notification handoff", () =>
                dispatcher.Dispatch(new PostPublication(postEntity.Id, postEntity.RouteLink, postEntity.PostContent,
                    postEntity.IsFirstPublication, postEntity.PreviousModifiedUtc), settings, request.Context.RootUrl));
        }

        return new SavePostResponse(postEntity.Id, postEntity.LastModifiedUtc, postEntity.Slug)
        {
            CreateTimeUtc = postEntity.CreateTimeUtc,
            PublishDate = postEntity.PubDateUtc
        };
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
}
