using LiteBus.Events.Abstractions;
using LiteBus.Outbox.Abstractions;
using Moonglade.Configuration;
using Moonglade.Email.Core;
using System.Text.Json.Serialization;

namespace Moonglade.Email;

public record CommentReplyEvent(
    string Email,
    string CommentContent,
    string Title,
    string ReplyContentHtml,
    string PostLink,
    [property: JsonIgnore] BlogSettingsSnapshot Snapshot) : IEvent;

public class CommentReplyNotificationHandler(
    IOutbox outbox,
    EmailCapabilityStatus capabilityStatus) : IEventHandler<CommentReplyEvent>
{
    public async Task HandleAsync(CommentReplyEvent notification, CancellationToken ct)
    {
        var settings = notification.Snapshot;
        var sender = settings.NotificationSettings.EmailDisplayName;
        if (!capabilityStatus.CanEnqueue(settings.NotificationSettings))
        {
            return;
        }

        var payload = new CommentReplyPayload
        {
            Email = notification.Email,
            CommentContent = notification.CommentContent,
            Title = notification.Title,
            ReplyContentHtml = notification.ReplyContentHtml,
            PostLink = notification.PostLink
        };

        await outbox.EnqueueAsync(new CommentReplyEmailRequested(sender, payload), ct);
    }
}
