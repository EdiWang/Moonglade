using Edi.TemplateEmail;
using Edi.TemplateEmail.Smtp;
using LiteBus.Events.Abstractions;
using LiteBus.Outbox.Abstractions;
using Moonglade.Email.Core;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Email;

public sealed record TestEmailRequested(string Recipient, string SenderDisplayName) : IEvent;

public sealed record NewCommentEmailRequested(string Recipient, string SenderDisplayName, NewCommentPayload Comment) : IEvent;

public sealed record CommentReplyEmailRequested(string SenderDisplayName, CommentReplyPayload Reply) : IEvent;

public sealed record WebmentionEmailRequested(string Recipient, string SenderDisplayName, PingPayload Mention) : IEvent;

public static class EmailContracts
{
    public static void RegisterEmailContracts(this OutboxModuleBuilder outbox)
    {
        outbox.Contracts.Register<TestEmailRequested>("moonglade.email.test", 1);
        outbox.Contracts.Register<NewCommentEmailRequested>("moonglade.email.new-comment", 1);
        outbox.Contracts.Register<CommentReplyEmailRequested>("moonglade.email.comment-reply", 1);
        outbox.Contracts.Register<WebmentionEmailRequested>("moonglade.email.webmention", 1);
    }
}

public sealed class EmailDeliveryHandler(
    MessageBuilder builder,
    EmailSettings smtp,
    IEmailDispatcher dispatcher) :
    IEventHandler<TestEmailRequested>,
    IEventHandler<NewCommentEmailRequested>,
    IEventHandler<CommentReplyEmailRequested>,
    IEventHandler<WebmentionEmailRequested>
{
    public Task HandleAsync(TestEmailRequested request, CancellationToken ct) =>
        SendAsync(request.Recipient, request.SenderDisplayName, builder.BuildTestNotification, ct);

    public Task HandleAsync(NewCommentEmailRequested request, CancellationToken ct) =>
        SendAsync(request.Recipient, request.SenderDisplayName,
            (to, _) => builder.BuildNewCommentNotification(to, Validate(request.Comment)), ct);

    public Task HandleAsync(CommentReplyEmailRequested request, CancellationToken ct) =>
        SendAsync(request.Reply?.Email, request.SenderDisplayName,
            (to, _) => builder.BuildCommentReplyNotification(to, Validate(request.Reply)), ct);

    public Task HandleAsync(WebmentionEmailRequested request, CancellationToken ct) =>
        SendAsync(request.Recipient, request.SenderDisplayName,
            (to, _) => builder.BuildPingNotification(to, Validate(request.Mention)), ct);

    private static readonly EmailAddressAttribute EmailAddress = new();

    private Task SendAsync(string recipient, string senderDisplayName,
        Func<string[], EmailSettings, CommonMailMessage> build, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(senderDisplayName) || senderDisplayName.Length > 64 ||
            string.IsNullOrWhiteSpace(recipient) || recipient.Length > 320 || !EmailAddress.IsValid(recipient))
        {
            throw new ValidationException("Invalid email recipient or sender display name.");
        }

        var settings = new EmailSettings
        {
            FromAddress = smtp.FromAddress,
            SenderAddress = smtp.SenderAddress,
            SmtpSettings = smtp.SmtpSettings,
            EmailDisplayName = senderDisplayName
        };
        var message = build([recipient], settings);
        ct.ThrowIfCancellationRequested();
        return dispatcher.SendAsync(message, settings);
    }

    private static T Validate<T>(T payload) where T : class
    {
        if (payload is null) throw new ValidationException("Missing email payload.");
        Validator.ValidateObject(payload, new ValidationContext(payload), validateAllProperties: true);
        return payload;
    }
}
