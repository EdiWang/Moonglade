using LiteBus.Events.Abstractions;
using LiteBus.Outbox.Abstractions;
using Moonglade.Auth;
using Moonglade.Configuration;
using Moonglade.Email.Core;
using Moonglade.Utils;
using System.Text.Json.Serialization;

namespace Moonglade.Email;

public record CommentEvent(
    string Username,
    string Email,
    string IPAddress,
    string PostTitle,
    string CommentContent,
    [property: JsonIgnore] BlogSettingsSnapshot Snapshot) : IEvent;

public class CommentNotificationEventHandler(
    IOutbox outbox,
    EmailCapabilityStatus capabilityStatus,
    IOwnerProfileReader ownerProfiles) : IEventHandler<CommentEvent>
{
    public async Task HandleAsync(CommentEvent notification, CancellationToken ct)
    {
        var settings = notification.Snapshot;
        var sender = settings.NotificationSettings.EmailDisplayName;
        if (!capabilityStatus.CanEnqueue(settings.NotificationSettings))
        {
            return;
        }

        var owner = await ownerProfiles.ReadProfileAsync(ct);
        if (owner is null) return;

        var payload = new NewCommentPayload
        {
            Username = notification.Username,
            Email = notification.Email,
            IpAddress = notification.IPAddress,
            PostTitle = notification.PostTitle,
            CommentContent = ContentProcessor.MarkdownToCommentHtml(notification.CommentContent,
                settings.CommentSettings.EnableMarkdownLinks)
        };

        await outbox.EnqueueAsync(new NewCommentEmailRequested(owner.Email, sender, payload), ct);
    }
}
