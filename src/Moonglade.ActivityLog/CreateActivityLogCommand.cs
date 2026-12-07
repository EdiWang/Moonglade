using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using System.Text.Json.Serialization;

namespace Moonglade.ActivityLog;

public record CreateActivityLogCommand(
    string EventKey,
    ActivityActorKind ActorKind,
    string? ActorDisplayName,
    string? TargetId = null,
    string? TargetDisplayName = null,
    IReadOnlyDictionary<string, object?>? Details = null,
    string? IpAddress = null,
    string? UserAgent = null,
    DateTime? EventTimeUtc = null) : ICommand
{
    public Guid? ActorAccountId { get; init; }

    [JsonIgnore]
    public string? TraceIdentifier { get; init; }

    public ActivityLogEntity CreateEntry()
    {
        var definition = ActivityEvents.Get(EventKey);
        if (!Enum.IsDefined(ActorKind))
            throw new ArgumentException("Unsupported activity actor kind.");

        if (ActorKind == ActivityActorKind.Collaborator && ActorAccountId.GetValueOrDefault() == Guid.Empty)
            throw new ArgumentException("Collaborator activity requires an account ID.");

        var isSystem = ActorKind == ActivityActorKind.System;
        return new ActivityLogEntity
        {
            EventKey = definition.Key,
            EventTimeUtc = EventTimeUtc ?? DateTime.UtcNow,
            ActorKind = ActorKind,
            ActorAccountId = isSystem || ActorAccountId == Guid.Empty ? null : ActorAccountId,
            ActorDisplayName = isSystem ? null : TruncateString(ActorDisplayName, 100),
            TargetId = TruncateString(TargetId, 100),
            TargetDisplayName = TruncateString(TargetDisplayName, 200),
            Details = ActivityLogDetails.Serialize(definition, Details),
            IpAddress = isSystem ? null : TruncateString(IpAddress, 50),
            UserAgent = isSystem ? null : TruncateString(UserAgent, 512)
        };
    }

    private static string? TruncateString(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

public class CreateActivityLogCommandHandler(
    BlogDbContext db,
    ILogger<CreateActivityLogCommandHandler> logger) : ICommandHandler<CreateActivityLogCommand>
{
    public async Task HandleAsync(CreateActivityLogCommand request, CancellationToken ct)
    {
        ActivityLogEntity? entity = null;
        try
        {
            entity = request.CreateEntry();

            await db.ActivityLog.AddAsync(entity, ct);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Activity recorded for {EventKey} with ID {ActivityLogId}", entity.EventKey, entity.Id);
        }
        catch (Exception e)
        {
            if (entity is not null)
            {
                db.Entry(entity).State = EntityState.Detached;
            }

            var safeEventKey = ActivityEvents.IsSupported(request.EventKey) ? request.EventKey : "(unsupported)";
            if (string.IsNullOrEmpty(request.TraceIdentifier))
            {
                logger.LogError("Activity logging failed for {EventKey}. Failure type: {FailureType}",
                    safeEventKey, e.GetType().Name);
            }
            else
            {
                logger.LogError("Activity logging failed for {EventKey}. Failure type: {FailureType}. Trace identifier: {TraceIdentifier}",
                    safeEventKey, e.GetType().Name, request.TraceIdentifier);
            }
        }
    }
}
