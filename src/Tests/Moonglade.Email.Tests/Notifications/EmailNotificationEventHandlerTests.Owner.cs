using Moonglade.Auth;
using System.Text.Json;

namespace Moonglade.Email.Tests.Notifications;

public partial class EmailNotificationEventHandlerTests
{
    [Theory]
    [InlineData(false, "Sender")]
    [InlineData(true, " ")]
    [InlineData(true, null)]
    public async Task NotificationsUnavailable_SkipAllMailBeforeReadingOwner(bool enabled, string displayName)
    {
        var ct = TestContext.Current.CancellationToken;
        var config = CreateBlogConfig();
        var snapshot = config.Capture();
        config.Publish(snapshot with
        {
            NotificationSettings = snapshot.NotificationSettings with
            {
                EnableEmailSending = enabled,
                EmailDisplayName = displayName
            }
        });
        var profiles = new ProfileReader();
        var queue = new CapturingOutbox();
        var status = CreateAvailableStatus();

        await new CommentNotificationEventHandler(queue.Outbox, status, profiles).HandleAsync(
            new CommentEvent("Reader", "visitor@example.test", "192.0.2.1", "Post", "Body", config.Capture()), ct);
        await new CommentReplyNotificationHandler(queue.Outbox, status).HandleAsync(
            new CommentReplyEvent("visitor@example.test", "Body", "Post", "Reply", "https://blog.example.test/post", config.Capture()), ct);
        await new MentionNotificationHandler(queue.Outbox, config, status, profiles).HandleAsync(
            new MentionEvent("Post", "example.test", "192.0.2.1", "https://example.test/post", "Source"), ct);
        await new TestNotificationHandler(queue.Outbox, config, status, profiles).HandleAsync(new TestEmailEvent(), ct);

        Assert.Empty(queue.Notifications);
        Assert.Equal(0, profiles.Reads);
    }

    [Theory]
    [InlineData("comment")]
    [InlineData("mention")]
    [InlineData("test")]
    public async Task OwnerNotification_CapturesRecipientOnceBeforeQueueAwait_AndNextOperationRefreshes(string kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var config = CreateBlogConfig();
        var profiles = new ProfileReader();
        var old = profiles.Owner!;
        var queue = new CapturingOutbox(pause: true);
        Task Send() => kind switch
        {
            "comment" => new CommentNotificationEventHandler(queue.Outbox, CreateAvailableStatus(), profiles)
                .HandleAsync(new CommentEvent("Visitor", "visitor@example.test", "192.0.2.1", "Retained post", "**Body**", config.Capture()), ct),
            "mention" => new MentionNotificationHandler(queue.Outbox, config, CreateAvailableStatus(), profiles)
                .HandleAsync(new MentionEvent("Retained post", "source.example.test", "192.0.2.1", "https://source.example.test/post", "Source"), ct),
            _ => new TestNotificationHandler(queue.Outbox, config, CreateAvailableStatus(), profiles).HandleAsync(new TestEmailEvent(), ct)
        };

        var pending = Send();
        await queue.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        profiles.Owner = old with { Email = "new@example.test" };
        queue.Resume.SetResult();
        await pending;
        string Recipient(object request) => kind switch
        {
            "comment" => Assert.IsType<NewCommentEmailRequested>(request).Recipient,
            "mention" => Assert.IsType<WebmentionEmailRequested>(request).Recipient,
            _ => Assert.IsType<TestEmailRequested>(request).Recipient
        };

        Assert.Equal(old.Email, Recipient(Assert.Single(queue.Notifications)));
        Assert.Equal(1, profiles.Reads);
        await Send();
        Assert.Equal(["admin@example.com", "new@example.test"], queue.Notifications.Select(Recipient));
        Assert.Equal(2, profiles.Reads);
        if (kind == "comment")
            Assert.Equal("Retained post", Assert.IsType<NewCommentEmailRequested>(queue.Notifications[0]).Comment.PostTitle);
        if (kind == "mention")
            Assert.Equal("https://source.example.test/post", Assert.IsType<WebmentionEmailRequested>(queue.Notifications[0]).Mention.SourceUrl);
    }

    [Fact]
    public async Task MissingOwner_SkipsOnlyOwnerDirectedMail_AndCommenterReplyRetainsRecipientAndPayload()
    {
        var ct = TestContext.Current.CancellationToken;
        var profiles = new ProfileReader { Owner = null };
        var queue = new CapturingOutbox();
        var config = CreateBlogConfig();
        var status = CreateAvailableStatus();

        await new CommentNotificationEventHandler(queue.Outbox, status, profiles)
            .HandleAsync(new CommentEvent("Visitor", "visitor@example.test", "192.0.2.1", "Post", "Body", config.Capture()), ct);
        await new MentionNotificationHandler(queue.Outbox, config, status, profiles)
            .HandleAsync(new MentionEvent("Post", "source.example.test", "192.0.2.1", "https://source.example.test/post", "Source"), ct);
        await new TestNotificationHandler(queue.Outbox, config, status, profiles).HandleAsync(new TestEmailEvent(), ct);
        Assert.Empty(queue.Notifications);
        Assert.Equal(3, profiles.Reads);

        await new CommentReplyNotificationHandler(queue.Outbox, status).HandleAsync(
            new CommentReplyEvent("visitor@example.test", "Original body", "Post", "<p>Reply</p>", "https://blog.example.test/post", config.Capture()), ct);

        var payload = Assert.IsType<CommentReplyEmailRequested>(Assert.Single(queue.Notifications)).Reply;
        Assert.Equal("visitor@example.test", payload.Email);
        Assert.Equal("Original body", payload.CommentContent);
        Assert.Equal("<p>Reply</p>", payload.ReplyContentHtml);
        Assert.Equal(3, profiles.Reads);
    }

    [Fact]
    public async Task TestNotification_SuppliedOwnerIsRetainedWithoutAmbientRead_AndIsNotSerialized()
    {
        var ct = TestContext.Current.CancellationToken;
        var profiles = new ProfileReader { Owner = null };
        var queue = new CapturingOutbox();
        var notification = new TestEmailEvent { Owner = new OwnerProfile(Guid.NewGuid(), "captured@example.test") };

        await new TestNotificationHandler(queue.Outbox, CreateBlogConfig(), CreateAvailableStatus(), profiles).HandleAsync(notification, ct);

        Assert.Equal("captured@example.test", Assert.IsType<TestEmailRequested>(Assert.Single(queue.Notifications)).Recipient);
        Assert.Equal(0, profiles.Reads);
        Assert.Equal("{}", JsonSerializer.Serialize(notification));
    }
}
