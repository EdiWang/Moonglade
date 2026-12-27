using LiteBus.Events.Abstractions;
using LiteBus.Outbox.Abstractions;
using Moonglade.Auth;
using Moonglade.Configuration;
using Moonglade.Email.Core;
using System.Text.Json.Serialization;

namespace Moonglade.Email;

public record TestEmailEvent : IEvent
{
    [JsonIgnore]
    public BlogSettingsSnapshot Snapshot { get; init; }

    [JsonIgnore]
    public OwnerProfile Owner { get; init; }
}

public class TestNotificationHandler(
    IOutbox outbox,
    IBlogConfig blogConfig,
    EmailCapabilityStatus capabilityStatus,
    IOwnerProfileReader ownerProfiles) : IEventHandler<TestEmailEvent>
{
    public async Task HandleAsync(TestEmailEvent notification, CancellationToken ct)
    {
        var settings = notification.Snapshot ?? blogConfig.Capture();
        var sender = settings.NotificationSettings.EmailDisplayName;
        if (!capabilityStatus.CanEnqueue(settings.NotificationSettings))
        {
            return;
        }

        var owner = notification.Owner ?? await ownerProfiles.ReadProfileAsync(ct);
        if (owner is null) return;

        await outbox.EnqueueAsync(new TestEmailRequested(owner.Email, sender), ct);
    }
}
