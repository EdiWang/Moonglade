using Edi.TemplateEmail;
using Edi.TemplateEmail.Smtp;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Testing;
using MailKit.Net.Smtp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.Auth;
using Moonglade.Configuration;
using Moonglade.Email.Core;
using Moq;

namespace Moonglade.Email.Tests.Outbox;

public sealed class EmailRequestTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly TestClock _clock = new();
    private readonly RecordingDispatcher _smtp = new();
    private readonly EmailSettings _settings = new()
    {
        SmtpSettings = new SmtpSettings("smtp.example.com", "sender@example.com", string.Empty, 587)
    };
    private ServiceProvider _provider;
    private AsyncServiceScope _scope;
    private IOutbox _queue;
    private OutboxTestHarness _harness;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await _connection.OpenAsync(ct);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddDbContextFactory<MailDb>(options => options.UseSqlite(_connection));
        services.AddSingleton<IEmailDispatcher>(_smtp);
        services.AddSingleton(_settings);
        services.AddSingleton<IEmailHelper>(new EmailHelper(Path.Join(AppContext.BaseDirectory, "mailConfiguration.xml")));
        services.AddSingleton<MessageBuilder>();
        services.AddLiteBus(bus =>
        {
            bus.AddMessaging(_ => { });
            bus.AddEvents(events => events.RegisterFromAssembly(typeof(EmailDeliveryHandler).Assembly));
            bus.AddOutbox(outbox =>
            {
                outbox.UseEntityFrameworkCoreStorage(storage => storage.UseDbContext<MailDb>()
                    .UseOptions(new EntityFrameworkCoreOutboxStoreOptions { LeaseProvider = EfCoreStorageProvider.Sqlite }));
                outbox.RegisterEmailContracts();
                outbox.UseInProcessDispatch();
                outbox.UseProcessorOptions(new OutboxProcessorOptions
                {
                    Retry = new()
                    {
                        MaxAttempts = 3,
                        InitialDelay = TimeSpan.FromMinutes(1),
                        IsPermanentFailure = EmailDeliveryFailureClassifier.IsPermanentFailure
                    }
                });
                outbox.EnableOutboxProcessor();
            });
        });
        services.DisableLiteBusBackgroundServices();
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _scope = _provider.CreateAsyncScope();
        var sp = _scope.ServiceProvider;
        await sp.GetRequiredService<MailDb>().Database.EnsureCreatedAsync(ct);
        _queue = sp.GetRequiredService<IOutbox>();
        _harness = OutboxTestHarness.Create(sp);
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task QueuedComment_RetainsOriginalOwnerSenderAndContentAfterProfileChanges()
    {
        var ct = TestContext.Current.CancellationToken;
        var profiles = new Mock<IOwnerProfileReader>();
        var owner = new OwnerProfile(Guid.NewGuid(), "original@example.test");
        profiles.Setup(reader => reader.ReadProfileAsync(ct)).ReturnsAsync(() => owner);
        var status = new EmailCapabilityStatusEvaluator(new EmailServiceOptionsValidator()).Evaluate(
            new EmailServiceOptions { SmtpServer = "smtp.example.test", SmtpUserName = "sender@example.test", SmtpPassword = "test" });
        var handler = new CommentNotificationEventHandler(_queue, status, profiles.Object);
        Task Notify(string name, string title) => handler.HandleAsync(
            new CommentEvent("Visitor", "reader@example.test", "192.0.2.1", title, "Body", new BlogSettingsSnapshot
            {
                NotificationSettings = new NotificationSettings { EnableEmailSending = true, EmailDisplayName = name }
            }), ct);

        await Notify("Original", "First");
        owner = owner with { Email = "updated@example.test" };
        await Notify("Updated", "Second");

        var staged = await _harness.ReadStagedAsync<NewCommentEmailRequested>(cancellationToken: ct);
        Assert.Equal(2, staged.Count);
        var requests = staged.Select(row => (row.Message.Recipient, row.Message.SenderDisplayName, row.Message.Comment.PostTitle));
        Assert.Contains(("original@example.test", "Original", "First"), requests);
        Assert.Contains(("updated@example.test", "Updated", "Second"), requests);
    }

    [Fact]
    public async Task TypedRequests_PreserveContentAndDeliverToOneRecipientEach()
    {
        var ct = TestContext.Current.CancellationToken;
        var body = new string('a', 5000);
        await _queue.EnqueueAsync(new TestEmailRequested("test@example.com", "Test Sender"), ct);
        await _queue.EnqueueAsync(new NewCommentEmailRequested("owner@example.com", "Comment Sender",
            new NewCommentPayload
            {
                Username = "Reader", Email = "reader@example.com", IpAddress = "192.0.2.1",
                PostTitle = "A post", CommentContent = body
            }), ct);
        await _queue.EnqueueAsync(new CommentReplyEmailRequested("Reply Sender", new CommentReplyPayload
        {
            Email = "reader@example.com", CommentContent = "Question", Title = "A post",
            ReplyContentHtml = "<strong>Answer</strong>", PostLink = "https://example.com/post"
        }), ct);
        await _queue.EnqueueAsync(new WebmentionEmailRequested("mention@example.com", "Mention Sender",
            new PingPayload
            {
                TargetPostTitle = "A post", Domain = "example.org", SourceIp = "192.0.2.2",
                SourceUrl = "https://example.org/article", SourceTitle = "Related article"
            }), ct);

        await AssertContractAsync<TestEmailRequested>("moonglade.email.test", ct);
        var comment = await AssertContractAsync<NewCommentEmailRequested>("moonglade.email.new-comment", ct);
        Assert.Equal(body, comment.Comment.CommentContent);
        await AssertContractAsync<CommentReplyEmailRequested>("moonglade.email.comment-reply", ct);
        await AssertContractAsync<WebmentionEmailRequested>("moonglade.email.webmention", ct);
        var rows = await _scope.ServiceProvider.GetRequiredService<MailDb>().OutboxMessages.AsNoTracking().ToListAsync(ct);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.True(string.IsNullOrEmpty(row.TenantId));
            Assert.Null(row.IdempotencyKey);
        });

        _settings.EmailDisplayName = "Changed after enqueue";
        await _harness.DeliverOneHopAsync(cancellationToken: ct);
        Assert.Equal(4, _smtp.Attempts.Count);
        AssertDelivery("test@example.com", "Test Sender", "Test Sender");
        AssertDelivery("owner@example.com", "Comment Sender", body);
        AssertDelivery("reader@example.com", "Reply Sender", "<strong>Answer</strong>");
        AssertDelivery("mention@example.com", "Mention Sender", "Related article");
        Assert.Equal("Changed after enqueue", _settings.EmailDisplayName);
    }

    [Fact]
    public async Task RecipientFailures_AreIndependentAndRespectRetryVisibility()
    {
        var ct = TestContext.Current.CancellationToken;
        _smtp.Failure = recipient => recipient switch
        {
            "busy@example.com" => new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxBusy, "Busy"),
            "bad@example.com" => new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxUnavailable, "Rejected"),
            _ => null
        };
        foreach (var recipient in new[] { "ok@example.com", "busy@example.com", "bad@example.com" })
            await _queue.EnqueueAsync(new TestEmailRequested(recipient, "Saved"), ct);

        await _harness.DeliverOneHopAsync(cancellationToken: ct);
        var permanent = Assert.Single(await _harness.ReadDeadLettersAsync<TestEmailRequested>(cancellationToken: ct));
        Assert.Equal("bad@example.com", permanent.Message.Recipient);
        Assert.Equal(1, permanent.Envelope.AttemptCount);
        _settings.EmailDisplayName = string.Empty;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var retry = Assert.Single(await _harness.ReadStagedAsync<TestEmailRequested>(OutboxStatus.Failed, cancellationToken: ct));
            Assert.Equal("busy@example.com", retry.Message.Recipient);
            Assert.Equal(attempt, retry.Envelope.AttemptCount);
            var due = retry.Envelope.VisibleAfter!.Value;
            _clock.Now = due.AddSeconds(-1);
            await _harness.DeliverOneHopAsync(cancellationToken: ct);
            Assert.Equal(attempt + 2, _smtp.Attempts.Count);
            _clock.Now = due.AddSeconds(1);
            await _harness.DeliverOneHopAsync(cancellationToken: ct);
        }

        var dead = await _harness.ReadDeadLettersAsync<TestEmailRequested>(cancellationToken: ct);
        Assert.Equal(2, dead.Count);
        Assert.Contains(dead, x => x.Message.Recipient == "busy@example.com" && x.Envelope.AttemptCount == 3);
        AssertDelivery("ok@example.com", "Saved", "Saved");
        Assert.Equal(5, _smtp.Attempts.Count);
        Assert.All(_smtp.Attempts, attempt => Assert.Equal("Saved", attempt.Sender));
    }

    [Fact]
    public async Task UnknownFailure_RetriesAndCanRecover()
    {
        var ct = TestContext.Current.CancellationToken;
        _smtp.Failure = _ => new InvalidOperationException("Unexpected failure");
        await _queue.EnqueueAsync(new TestEmailRequested("test@example.com", "Saved"), ct);
        await _harness.DeliverOneHopAsync(cancellationToken: ct);
        var failed = Assert.Single(await _harness.ReadStagedAsync<TestEmailRequested>(OutboxStatus.Failed, cancellationToken: ct));
        _clock.Now = failed.Envelope.VisibleAfter!.Value.AddSeconds(1);
        _smtp.Failure = null;
        await _harness.DeliverOneHopAsync(cancellationToken: ct);
        var sent = Assert.Single(await _harness.ReadStagedAsync<TestEmailRequested>(OutboxStatus.Published, cancellationToken: ct));
        Assert.Equal(2, sent.Envelope.AttemptCount);
    }

    [Fact]
    public async Task InvalidRequests_DeadLetterWithoutSmtp()
    {
        var ct = TestContext.Current.CancellationToken;
        await _queue.EnqueueAsync(new TestEmailRequested("a@example.com;b@example.com", "Sender"), ct);
        await _queue.EnqueueAsync(new TestEmailRequested(null, "Sender"), ct);
        await _queue.EnqueueAsync(new TestEmailRequested(new string('a', 309) + "@example.com", "Sender"), ct);
        await _queue.EnqueueAsync(new TestEmailRequested("test@example.com", " "), ct);
        await _queue.EnqueueAsync(new NewCommentEmailRequested("test@example.com", "Sender", new NewCommentPayload()), ct);
        await _queue.EnqueueAsync(new CommentReplyEmailRequested("Sender", null), ct);
        await _harness.DeliverOneHopAsync(cancellationToken: ct);
        Assert.Empty(_smtp.Attempts);
        Assert.Equal(4, (await _harness.ReadDeadLettersAsync<TestEmailRequested>(cancellationToken: ct)).Count);
        Assert.Single(await _harness.ReadDeadLettersAsync<NewCommentEmailRequested>(cancellationToken: ct));
        Assert.Single(await _harness.ReadDeadLettersAsync<CommentReplyEmailRequested>(cancellationToken: ct));
    }

    [Fact]
    public async Task MalformedStoredPayload_DeadLettersOnFirstAttemptWithoutSmtp()
    {
        var ct = TestContext.Current.CancellationToken;
        await _queue.EnqueueAsync(new TestEmailRequested("test@example.com", "Saved"), ct);
        var db = _scope.ServiceProvider.GetRequiredService<MailDb>();
        await db.OutboxMessages.ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, "{"), ct);

        await _scope.ServiceProvider.GetRequiredService<IOutboxProcessor>().ProcessPendingAsync(ct);

        Assert.Empty(_smtp.Attempts);
        var row = await db.OutboxMessages.AsNoTracking().SingleAsync(ct);
        Assert.Equal(OutboxStatus.DeadLettered, row.Status);
        Assert.Equal(1, row.AttemptCount);
    }

    [Fact]
    public async Task CancelledDispatch_DoesNotCallSmtp()
    {
        var ct = TestContext.Current.CancellationToken;
        await _queue.EnqueueAsync(new TestEmailRequested("test@example.com", "Saved"), ct);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _harness.DeliverOneHopAsync(cancellationToken: cancellation.Token));
        Assert.Empty(_smtp.Attempts);
        Assert.Single(await _harness.ReadStagedAsync<TestEmailRequested>(cancellationToken: ct));
    }

    private async Task<T> AssertContractAsync<T>(string name, CancellationToken ct) where T : notnull
    {
        var staged = Assert.Single(await _harness.ReadStagedAsync<T>(cancellationToken: ct));
        Assert.Equal(name, staged.Envelope.ContractName);
        Assert.Equal(1, staged.Envelope.ContractVersion);
        Assert.True(string.IsNullOrEmpty(staged.Envelope.TenantId));
        Assert.Null(staged.Envelope.IdempotencyKey);
        return staged.Message;
    }

    private void AssertDelivery(string recipient, string sender, string content)
    {
        var delivery = Assert.Single(_smtp.Attempts, x => x.Recipient == recipient);
        Assert.Equal(sender, delivery.Sender);
        Assert.Contains(content, delivery.Body);
    }

    private sealed class MailDb(DbContextOptions<MailDb> options) : DbContext(options), IOutboxDbContext
    {
        public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.GetModelBuilderConfiguration(provider: EfCoreStorageProvider.Sqlite);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingDispatcher : IEmailDispatcher
    {
        public List<(string Recipient, string Sender, string Body)> Attempts { get; } = [];
        public Func<string, Exception> Failure { get; set; }

        public Task SendAsync(CommonMailMessage message, EmailSettings settings)
        {
            var recipient = Assert.Single(message.Receipts);
            Attempts.Add((recipient, settings.EmailDisplayName, message.Body));
            if (Failure?.Invoke(recipient) is { } error) throw error;
            return Task.CompletedTask;
        }
    }
}
