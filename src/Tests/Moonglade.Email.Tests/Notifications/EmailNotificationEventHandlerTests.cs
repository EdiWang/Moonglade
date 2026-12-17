#nullable enable annotations

using Moonglade.Auth;
using Moonglade.Configuration;
using Moonglade.Email.Core;
using LiteBus.Outbox.Abstractions;
using Moq;

namespace Moonglade.Email.Tests.Notifications;

public partial class EmailNotificationEventHandlerTests
{
    [Fact]
    public async Task CommentNotification_UsesSnapshotSuppliedByEachOperation()
    {
        var config = CreateBlogConfig();
        var retained = config.Capture();
        var queue = new CapturingOutbox();
        var profiles = new ProfileReader();
        var handler = new CommentNotificationEventHandler(queue.Outbox, CreateAvailableStatus(), profiles);
        config.Publish(retained with
        {
            NotificationSettings = retained.NotificationSettings with { EnableEmailSending = false }
        });

        await handler.HandleAsync(new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Post", "Content", retained),
            TestContext.Current.CancellationToken);

        Assert.Equal("admin@example.com", Assert.IsType<NewCommentEmailRequested>(Assert.Single(queue.Notifications)).Recipient);

        await handler.HandleAsync(new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Post", "Content", config.Capture()),
            TestContext.Current.CancellationToken);

        Assert.Single(queue.Notifications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommentNotificationEventHandler_UsesConfiguredMarkdownLinks(bool? enableLinks)
    {
        var blogConfig = CreateBlogConfig();
        blogConfig.Publish(blogConfig.Capture() with { CommentSettings = blogConfig.Capture().CommentSettings with { EnableMarkdownLinks = enableLinks ?? false } });
        var queue = new CapturingOutbox();
        var handler = new CommentNotificationEventHandler(queue.Outbox, CreateAvailableStatus(), new ProfileReader());
        const string markdown = "[example](https://example.com)";

        await handler.HandleAsync(new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Post", markdown, blogConfig.Capture()),
            TestContext.Current.CancellationToken);

        var payload = Assert.IsType<NewCommentEmailRequested>(Assert.Single(queue.Notifications)).Comment;
        if (enableLinks == true)
        {
            Assert.Contains("<a href=\"https://example.com\"", payload.CommentContent);
        }
        else
        {
            Assert.Contains(markdown, payload.CommentContent);
            Assert.DoesNotContain("<a", payload.CommentContent);
        }
    }

    [Fact]
    public async Task CommentNotificationEventHandler_WhenEmailSendingEnabled_EnqueuesNewCommentNotification()
    {
        var queue = new CapturingOutbox();
        var handler = new CommentNotificationEventHandler(queue.Outbox, CreateAvailableStatus(), new ProfileReader());

        await handler.HandleAsync(
            new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Hello Post", "**Great** post", CreateBlogConfig().Capture()),
            TestContext.Current.CancellationToken);

        var notification = Assert.IsType<NewCommentEmailRequested>(Assert.Single(queue.Notifications));
        Assert.Equal("Blog", notification.SenderDisplayName);
        Assert.Equal("admin@example.com", notification.Recipient);
        var payload = notification.Comment;
        Assert.Equal("Reader", payload.Username);
        Assert.Equal("reader@example.com", payload.Email);
        Assert.Equal("127.0.0.1", payload.IpAddress);
        Assert.Equal("Hello Post", payload.PostTitle);
        Assert.Contains("<strong>Great</strong>", payload.CommentContent);
    }

    [Fact]
    public async Task CommentNotificationEventHandler_WhenEmailSendingDisabled_DoesNotEnqueue()
    {
        var queue = new CapturingOutbox();
        var blogConfig = CreateBlogConfig();
        blogConfig.Publish(blogConfig.Capture() with { NotificationSettings = blogConfig.Capture().NotificationSettings with { EnableEmailSending = false } });
        var handler = new CommentNotificationEventHandler(queue.Outbox, CreateAvailableStatus(), new ProfileReader());

        await handler.HandleAsync(
            new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Hello Post", "Great post", blogConfig.Capture()),
            TestContext.Current.CancellationToken);

        Assert.Empty(queue.Notifications);
    }

    [Fact]
    public async Task CommentNotificationEventHandler_WhenEmailCapabilityUnavailable_DoesNotEnqueue()
    {
        var queue = new CapturingOutbox();
        var handler = new CommentNotificationEventHandler(queue.Outbox, CreateUnavailableStatus(), new ProfileReader());

        await handler.HandleAsync(
            new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Hello Post", "Great post", CreateBlogConfig().Capture()),
            TestContext.Current.CancellationToken);

        Assert.Empty(queue.Notifications);
    }

    [Fact]
    public async Task CommentReplyNotificationHandler_WhenEmailSendingEnabled_EnqueuesAdminReplyNotification()
    {
        var queue = new CapturingOutbox();
        var handler = new CommentReplyNotificationHandler(queue.Outbox, CreateAvailableStatus());

        await handler.HandleAsync(
            new CommentReplyEvent(
                "reader@example.com",
                "Original comment",
                "Hello Post",
                "<p>Thanks</p>",
                "https://blog.example/post", CreateBlogConfig().Capture()),
            TestContext.Current.CancellationToken);

        var notification = Assert.IsType<CommentReplyEmailRequested>(Assert.Single(queue.Notifications));
        Assert.Equal("Blog", notification.SenderDisplayName);
        var payload = notification.Reply;
        Assert.Equal("reader@example.com", payload.Email);
        Assert.Equal("Original comment", payload.CommentContent);
        Assert.Equal("Hello Post", payload.Title);
        Assert.Equal("<p>Thanks</p>", payload.ReplyContentHtml);
        Assert.Equal("https://blog.example/post", payload.PostLink);
    }

    [Fact]
    public async Task CommentReplyNotificationHandler_WhenEmailCapabilityUnavailable_DoesNotEnqueue()
    {
        var queue = new CapturingOutbox();
        var handler = new CommentReplyNotificationHandler(queue.Outbox, CreateUnavailableStatus());

        await handler.HandleAsync(
            new CommentReplyEvent(
                "reader@example.com",
                "Original comment",
                "Hello Post",
                "<p>Thanks</p>",
                "https://blog.example/post", CreateBlogConfig().Capture()),
            TestContext.Current.CancellationToken);

        Assert.Empty(queue.Notifications);
    }

    [Fact]
    public async Task MentionNotificationHandler_WhenEmailSendingEnabled_EnqueuesBeingPingedNotification()
    {
        var queue = new CapturingOutbox();
        var handler = new MentionNotificationHandler(queue.Outbox, CreateBlogConfig(), CreateAvailableStatus(), new ProfileReader());

        await handler.HandleAsync(
            new MentionEvent(
                "Target Post",
                "source.example",
                "127.0.0.1",
                "https://source.example/post",
                "Source Post"),
            TestContext.Current.CancellationToken);

        var notification = Assert.IsType<WebmentionEmailRequested>(Assert.Single(queue.Notifications));
        Assert.Equal("Blog", notification.SenderDisplayName);
        Assert.Equal("admin@example.com", notification.Recipient);
        var payload = notification.Mention;
        Assert.Equal("Target Post", payload.TargetPostTitle);
        Assert.Equal("source.example", payload.Domain);
        Assert.Equal("127.0.0.1", payload.SourceIp);
        Assert.Equal("https://source.example/post", payload.SourceUrl);
        Assert.Equal("Source Post", payload.SourceTitle);
    }

    [Fact]
    public async Task MentionNotificationHandler_WhenEmailCapabilityUnavailable_DoesNotEnqueue()
    {
        var queue = new CapturingOutbox();
        var handler = new MentionNotificationHandler(
            queue.Outbox,
            CreateBlogConfig(),
            CreateUnavailableStatus(), new ProfileReader());

        await handler.HandleAsync(
            new MentionEvent(
                "Target Post",
                "source.example",
                "127.0.0.1",
                "https://source.example/post",
                "Source Post"),
            TestContext.Current.CancellationToken);

        Assert.Empty(queue.Notifications);
    }

    [Fact]
    public async Task TestNotificationHandler_WhenEmailSendingEnabled_EnqueuesTestMailNotification()
    {
        var queue = new CapturingOutbox();
        var handler = new TestNotificationHandler(queue.Outbox, CreateBlogConfig(), CreateAvailableStatus(), new ProfileReader());

        await handler.HandleAsync(new TestEmailEvent(), TestContext.Current.CancellationToken);

        var notification = Assert.IsType<TestEmailRequested>(Assert.Single(queue.Notifications));
        Assert.Equal("Blog", notification.SenderDisplayName);
        Assert.Equal("admin@example.com", notification.Recipient);
    }

    [Fact]
    public async Task TestNotificationHandler_WhenEmailCapabilityUnavailable_DoesNotEnqueue()
    {
        var queue = new CapturingOutbox();
        var handler = new TestNotificationHandler(
            queue.Outbox,
            CreateBlogConfig(),
            CreateUnavailableStatus(), new ProfileReader());

        await handler.HandleAsync(new TestEmailEvent(), TestContext.Current.CancellationToken);

        Assert.Empty(queue.Notifications);
    }

    private static BlogConfig CreateBlogConfig() => new(new BlogSettingsSnapshot
    {
        NotificationSettings = new NotificationSettings
        {
            EnableEmailSending = true,
            EmailDisplayName = "Blog"
        }
    });

    private static EmailCapabilityStatus CreateAvailableStatus() => CreateStatus(
        new EmailServiceOptions
        {
            SmtpServer = "smtp.example.com",
            SmtpUserName = "sender@example.com",
            SmtpPassword = "password",
            SmtpPort = 587
        });

    private static EmailCapabilityStatus CreateUnavailableStatus() => CreateStatus(new EmailServiceOptions());

    private static EmailCapabilityStatus CreateStatus(EmailServiceOptions options) =>
        new EmailCapabilityStatusEvaluator(new EmailServiceOptionsValidator()).Evaluate(options);

    private sealed class CapturingOutbox
    {
        private readonly Mock<IOutbox> _outbox = new(MockBehavior.Strict);
        public IOutbox Outbox => _outbox.Object;
        public List<object> Notifications { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CapturingOutbox(bool pause = false)
        {
            if (!pause) Resume.SetResult();
            Capture<TestEmailRequested>();
            Capture<NewCommentEmailRequested>();
            Capture<CommentReplyEmailRequested>();
            Capture<WebmentionEmailRequested>();
        }

        private void Capture<T>() where T : notnull =>
            _outbox.Setup(x => x.EnqueueAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
                .Returns(async (T request, CancellationToken ct) =>
                {
                    Notifications.Add(request);
                    Started.TrySetResult();
                    await Resume.Task.WaitAsync(ct);
                    return default(OutboxReceipt<T>);
                });
    }

    private sealed class ProfileReader : IOwnerProfileReader
    {
        public Task<OwnerPresentation> ReadPresentationAsync(CancellationToken ct = default) =>
            Task.FromResult(OwnerPresentation.Default);

        public OwnerProfile? Owner { get; set; } = new(Guid.NewGuid(), "admin@example.com");
        public int Reads { get; private set; }
        public Task<OwnerProfile?> ReadProfileAsync(CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult(Owner);
        }
    }
}
