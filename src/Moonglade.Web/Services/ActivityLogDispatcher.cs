#nullable enable

using LiteBus.Commands.Abstractions;
using Moonglade.ActivityLog;
using System.Security.Claims;

namespace Moonglade.Web.Services;

internal enum ActivityLogDispatchSource
{
    Controller,
    Authentication,
    PostSave,
    ScheduledPublication
}

internal static class ActivityLogDispatcher
{
    public static Task SendForRequestAsync(
        ICommandMediator commandMediator,
        ILogger logger,
        HttpContext context,
        string eventKey,
        string? targetDisplayName,
        IReadOnlyDictionary<string, object?>? details = null,
        string? targetId = null,
        ClaimsPrincipal? principal = null) =>
        SendAsync(
            commandMediator,
            logger,
            eventKey,
            () => CreateForRequest(context, eventKey, targetDisplayName, details, targetId, principal),
            principal is null ? ActivityLogDispatchSource.Controller : ActivityLogDispatchSource.Authentication,
            context.TraceIdentifier);

    internal static CreateActivityLogCommand CreateForRequest(
        HttpContext context,
        string eventKey,
        string? targetDisplayName,
        IReadOnlyDictionary<string, object?>? details,
        string? targetId,
        ClaimsPrincipal? principal = null)
    {
        var actor = ActivityActor.FromPrincipal(principal ?? context.User);
        return new CreateActivityLogCommand(
            eventKey,
            actor.Kind,
            actor.DisplayName,
            targetId,
            targetDisplayName,
            details,
            context.Connection.RemoteIpAddress?.ToString(),
            context.Request.Headers.UserAgent.ToString())
        { ActorAccountId = actor.AccountId };
    }

    public static async Task SendAsync(
        ICommandMediator commandMediator,
        ILogger logger,
        string eventKey,
        Func<CreateActivityLogCommand> createCommand,
        ActivityLogDispatchSource source,
        string? traceIdentifier = null,
        CancellationToken ct = default)
    {
        try
        {
            await commandMediator.SendAsync(createCommand() with { TraceIdentifier = traceIdentifier }, ct);
        }
        catch (Exception exception)
        {
            var safeEventKey = ActivityEvents.IsSupported(eventKey) ? eventKey : "(unsupported)";
            switch (source)
            {
                case ActivityLogDispatchSource.Controller:
                    logger.LogError(
                        "Changes saved, but activity logging failed for {EventKey}. Failure type: {FailureType}. Trace identifier: {TraceIdentifier}",
                        safeEventKey, exception.GetType().Name, traceIdentifier);
                    break;
                case ActivityLogDispatchSource.Authentication:
                    logger.LogError(
                        "Account session activity logging failed for {EventKey}. Failure type: {FailureType}. Trace identifier: {TraceIdentifier}",
                        safeEventKey, exception.GetType().Name, traceIdentifier);
                    break;
                case ActivityLogDispatchSource.PostSave:
                    if (string.IsNullOrEmpty(traceIdentifier))
                    {
                        logger.LogError(
                            "Post was saved, but activity logging failed for event {EventKey}. Failure type: {FailureType}.",
                            safeEventKey, exception.GetType().Name);
                    }
                    else
                    {
                        logger.LogError(
                            "Post was saved, but activity logging failed for event {EventKey}. Failure type: {FailureType}. Trace identifier: {TraceIdentifier}",
                            safeEventKey, exception.GetType().Name, traceIdentifier);
                    }
                    break;
                case ActivityLogDispatchSource.ScheduledPublication:
                    logger.LogError(
                        "Scheduled publication activity logging failed for {EventKey}. Failure type: {FailureType}",
                        safeEventKey, exception.GetType().Name);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(source));
            }
        }
    }
}
