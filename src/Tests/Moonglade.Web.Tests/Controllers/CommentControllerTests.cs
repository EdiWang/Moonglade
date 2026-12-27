using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moonglade.ActivityLog;
using Moonglade.Configuration;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Data;
using Moonglade.Email.Core;
using Moonglade.Email;
using Moonglade.Features.Comment;
using Moonglade.Moderation;
using Moonglade.Web.Configuration;
using Moonglade.Web.Controllers;
using Moonglade.Web.Services;
using Moonglade.Web.Tests.TestSupport;
using Moq;
using System.Net.Http.Json;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;

namespace Moonglade.Web.Tests.Controllers;

public class CommentControllerTests
{
    [Fact]
    public void CommentMessages_KeepSettingsOutOfSerializedData()
    {
        var snapshot = _blogConfig.Capture();
        object[] messages =
        [
            new CreateCommentCommand(Guid.NewGuid(), CreateCommentRequest(), "127.0.0.1", snapshot),
            new ReplyCommentCommand(Guid.NewGuid(), "Thanks", snapshot),
            new CommentEvent("Reader", "reader@example.com", "127.0.0.1", "Post", "Comment", snapshot),
            new CommentReplyEvent("reader@example.com", "Comment", "Post", "Thanks", "/post", snapshot)
        ];

        foreach (var message in messages)
        {
            var json = JsonSerializer.SerializeToElement(message);
            Assert.False(json.TryGetProperty("Snapshot", out _));
        }
    }

    [Fact]
    public async Task Create_RetainsCapturedReviewAndNotificationPolicyAcrossDomainSave()
    {
        _blogConfig.Publish(_blogConfig.Capture() with
        {
            CommentSettings = _blogConfig.Capture().CommentSettings with { RequireCommentReview = false },
            NotificationSettings = new NotificationSettings { SendEmailOnNewComment = true }
        });
        var original = _blogConfig.Capture();
        _commandMediator.SetResult<CreateCommentCommand, CommentDetailedItem?>(new CommentDetailedItem
        {
            Id = Guid.NewGuid(),
            Username = "Reader",
            Email = "reader@example.com",
            CommentContent = "Content",
            PostTitle = "Post"
        });
        _commandMediator.BeforeResult = _ => _blogConfig.Publish(original with
        {
            CommentSettings = original.CommentSettings with { RequireCommentReview = true },
            NotificationSettings = new NotificationSettings { SendEmailOnNewComment = false }
        });
        var controller = CreateController();

        var result = Assert.IsType<OkObjectResult>(await controller.Create(Guid.NewGuid(), CreateCommentRequest()));

        Assert.False((bool)result.Value!.GetType().GetProperty(nameof(CommentSettings.RequireCommentReview))!.GetValue(result.Value)!);
        Assert.Same(original, _commandMediator.Single<CreateCommentCommand>().Snapshot);
        var sent = Assert.Single(_eventMediator.Invocations, call => call.Arguments[0] is CommentEvent);
        Assert.Same(original, Assert.IsType<CommentEvent>(sent.Arguments[0]).Snapshot);
    }

    private readonly BlogConfig _blogConfig = new(new BlogSettingsSnapshot
    {
        CommentSettings = new CommentSettings
        {
            EnableComments = true,
            RequireCommentReview = false
        },
        NotificationSettings = new NotificationSettings()
    });
    private readonly RecordingCommandMediator _commandMediator = new();
    private readonly Mock<IQueryMediator> _queryMediator = new();
    private readonly Mock<IEventMediator> _eventMediator = new();
    private readonly Mock<IModeratorService> _moderator = new();

    public CommentControllerTests()
    {
        _eventMediator
            .Setup(x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public void Create_UsesCommentRateLimitPolicy()
    {
        var method = typeof(CommentController).GetMethod(nameof(CommentController.Create));

        var attribute = method!.GetCustomAttribute<EnableRateLimitingAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(CommentRateLimitPolicy.PolicyName, attribute.PolicyName);
    }

    [Fact]
    public async Task Create_WhenCommentsDisabled_ReturnsForbid()
    {
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { EnableComments = false } });
        var controller = CreateController();

        var result = await controller.Create(Guid.NewGuid(), CreateCommentRequest());

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Create_WhenEmailIsInvalid_ReturnsValidationProblem()
    {
        var controller = CreateController();

        var result = await controller.Create(Guid.NewGuid(), CreateCommentRequest("bad-email"));

        var problemResult = Assert.IsType<ObjectResult>(result);
        Assert.IsType<ValidationProblemDetails>(problemResult.Value);
        Assert.True(controller.ModelState.ContainsKey(nameof(CommentRequest.Email)));
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Create_WhenHoneypotIsFilled_ReturnsValidationProblem()
    {
        var controller = CreateController();
        var request = CreateCommentRequest();
        request.Source = "filled";

        var result = await controller.Create(Guid.NewGuid(), request);

        var problemResult = Assert.IsType<ObjectResult>(result);
        Assert.IsType<ValidationProblemDetails>(problemResult.Value);
        Assert.True(controller.ModelState.ContainsKey(nameof(CommentRequest.Source)));
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Create_WhenBlockFilterDetectsContent_ReturnsValidationProblem()
    {
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { EnableWordFilter = true } });
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { WordFilterMode = WordFilterMode.Block } });
        _moderator
            .Setup(x => x.Detect(It.Is<string[]>(items => items.SequenceEqual(new[] { "reader", "Hello world" })), It.IsAny<string>()))
            .Returns(true);
        var controller = CreateController();

        var result = await controller.Create(Guid.NewGuid(), CreateCommentRequest());

        var problemResult = Assert.IsType<ObjectResult>(result);
        Assert.IsType<ValidationProblemDetails>(problemResult.Value);
        Assert.True(controller.ModelState.ContainsKey(nameof(CommentRequest.Content)));
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Create_WhenMaskFilterEnabled_DispatchesMaskedPayloadWithoutVisitorAudit()
    {
        var postId = Guid.NewGuid();
        var request = CreateCommentRequest();
        var comment = new CommentDetailedItem
        {
            Id = Guid.NewGuid(),
            Username = "masked-reader",
            Email = request.Email,
            IpAddress = "127.0.0.1",
            PostTitle = "Hello Post",
            CommentContent = "masked-content",
            CreateTimeUtc = DateTime.UtcNow,
            IsApproved = true
        };
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { EnableWordFilter = true } });
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { WordFilterMode = WordFilterMode.Mask } });
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { RequireCommentReview = false } });
        _commandMediator.SetResult<CreateCommentCommand, CommentDetailedItem?>(comment);
        _moderator.Setup(x => x.Mask("reader", "Hello world", It.IsAny<string>()))
            .Returns(("masked-reader", "masked-content"));
        var controller = CreateController(remoteIpAddress: IPAddress.Parse("127.0.0.1"), userAgent: "unit-test-agent");

        var result = await controller.Create(postId, request);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.False((bool)okResult.Value!.GetType().GetProperty(nameof(CommentSettings.RequireCommentReview))!.GetValue(okResult.Value)!);
        Assert.True((long)okResult.Value.GetType().GetProperty("FormRenderedUtc")!.GetValue(okResult.Value)! > 0);
        var command = _commandMediator.Single<CreateCommentCommand>();
        Assert.Equal(postId, command.PostId);
        Assert.Same(request, command.Payload);
        Assert.Equal("masked-reader", command.Payload.Username);
        Assert.Equal("masked-content", command.Payload.Content);
        Assert.Equal("127.0.0.1", command.IpAddress);

        Assert.Single(_commandMediator.Commands);
        Assert.Empty(_commandMediator.Commands.OfType<CreateActivityLogCommand>());
        _eventMediator.Verify(
            x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task Create_WithRealPersistence_SavesCommentIndependentlyOfEmail(bool review, bool notify, bool rejectEnqueue)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var store = await ActivityLogTestStore.CreateAsync(1, ct);
        var historical = Assert.Single(await store.ReadLogsAsync(ct));
        store.Config.Publish(store.Config.Capture() with
        {
            CommentSettings = store.Config.Capture().CommentSettings with
            {
                EnableComments = true,
                RequireCommentReview = review,
                CloseCommentAfterDays = 0,
                EnableWordFilter = true,
                WordFilterMode = WordFilterMode.Mask,
                WordFilterKeywords = "bad"
            },
            NotificationSettings = new NotificationSettings { EnableEmailSending = true, SendEmailOnNewComment = notify, EmailDisplayName = "Blog" }
        });
        using var scope = store.Services.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<BlogDbContext>();
        await services.GetRequiredService<Moonglade.Auth.OwnerAccountStore>().CreateProfileAsync("owner@example.com", ct);
        var postId = Guid.NewGuid();
        var published = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Post.Add(new PostEntity
        {
            Id = postId,
            Title = "Synthetic public post",
            Slug = "synthetic-public-post",
            Author = "Admin",
            PostContent = "Public content",
            ContentAbstract = "Public abstract",
            PostStatus = PostStatus.Published,
            PubDateUtc = published,
            CreateTimeUtc = published,
            LastModifiedUtc = published,
            RouteLink = "2026/11/1/synthetic-public-post",
            ContentLanguageCode = "en-us",
            ContentType = "html",
            CommentEnabled = true
        });
        await db.SaveChangesAsync(ct);
        if (rejectEnqueue)
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER reject_mail BEFORE INSERT ON litebus_outbox_messages BEGIN SELECT RAISE(ABORT, 'Mail enqueue rejected'); END;", ct);
        }
        var logger = new Mock<ILogger<CommentController>>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        store.ConfigureServices(builder.Services);
        builder.Services.AddSingleton(logger.Object);
        builder.Services.AddSingleton<IModeratorService, MoongladeModeratorService>();
        builder.Services.AddSingleton<CommentSubmissionGuard>();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(Moonglade.Auth.BlogAuthSchemas.ContentManagementPolicy, policy => policy.RequireAuthenticatedUser());
        builder.Services.AddControllers().AddApplicationPart(typeof(CommentController).Assembly);
        await using var app = builder.Build();
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.40");
            return next(context);
        });
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        var request = CreateCommentRequest();
        request.Username = "bad reader";
        request.Content = "A bad comment";
        var before = DateTime.UtcNow;

        using var response = await client.PostAsJsonAsync($"/api/comment/{postId}", request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(review, body.GetProperty("requireCommentReview").GetBoolean());
        var comment = await db.Comment.AsNoTracking().SingleAsync(ct);
        Assert.Equal(postId, comment.PostId);
        Assert.Equal(!review, comment.IsApproved);
        Assert.Equal(review ? "bad reader" : "*** reader", comment.Username);
        Assert.Equal(review ? "A bad comment" : "A *** comment", comment.CommentContent);
        Assert.Equal("reader@example.com", comment.Email);
        Assert.Equal("192.0.2.40", comment.IPAddress);
        Assert.Equal(DateTimeKind.Utc, comment.CreateTimeUtc.Kind);
        Assert.InRange(comment.CreateTimeUtc, before, DateTime.UtcNow);
        var audit = Assert.Single(await store.ReadLogsAsync(ct));
        Assert.Equal((historical.Id, historical.EventKey, historical.TargetDisplayName, historical.Details),
            (audit.Id, audit.EventKey, audit.TargetDisplayName, audit.Details));
        var outbox = await db.OutboxMessages.AsNoTracking().ToListAsync(ct);
        if (rejectEnqueue)
        {
            Assert.Contains(logger.Invocations, call =>
                call.Method.Name == nameof(ILogger.Log) &&
                call.Arguments[0] is LogLevel.Error &&
                call.Arguments[3] is Exception error &&
                error.GetBaseException().Message.Contains("Mail enqueue rejected", StringComparison.Ordinal));
        }
        if (!notify || rejectEnqueue)
        {
            Assert.Empty(outbox);
            return;
        }
        var mail = Assert.Single(outbox);
        Assert.Equal("moonglade.email.new-comment", mail.ContractName);
        Assert.Equal(OutboxStatus.Pending, mail.Status);
        Assert.Equal(0, mail.AttemptCount);
        Assert.Equal(TimeSpan.Zero, mail.CreatedAt.Offset);
        var email = JsonSerializer.Deserialize<NewCommentEmailRequested>(mail.Payload, JsonSerializerOptions.Web)!;
        Assert.Equal("owner@example.com", email.Recipient);
        Assert.Equal("Blog", email.SenderDisplayName);
        var payload = email.Comment;
        Assert.Equal(review ? "bad reader" : "*** reader", payload.Username);
        Assert.Equal("reader@example.com", payload.Email);
        Assert.Equal("192.0.2.40", payload.IpAddress);
        Assert.Equal("Synthetic public post", payload.PostTitle);
        Assert.Equal(review ? "<p>A bad comment</p>\n" : "<p>A *** comment</p>\n",
            payload.CommentContent);
    }

    [Fact]
    public async Task Create_WhenNewCommentEmailEnabled_PublishesCommentEvent()
    {
        var postId = Guid.NewGuid();
        var request = CreateCommentRequest();
        var comment = new CommentDetailedItem
        {
            Id = Guid.NewGuid(),
            Username = "reader",
            Email = request.Email,
            IpAddress = "127.0.0.1",
            PostTitle = "Hello Post",
            CommentContent = "Hello world",
            CreateTimeUtc = DateTime.UtcNow,
            IsApproved = true
        };
        _blogConfig.Publish(_blogConfig.Capture() with { NotificationSettings = _blogConfig.Capture().NotificationSettings with { SendEmailOnNewComment = true } });
        _commandMediator.SetResult<CreateCommentCommand, CommentDetailedItem?>(comment);
        using var requestAbortedSource = new CancellationTokenSource();
        var controller = CreateController(
            remoteIpAddress: IPAddress.Parse("127.0.0.1"),
            configureHttpContext: httpContext => httpContext.RequestAborted = requestAbortedSource.Token);

        await controller.Create(postId, request);

        _eventMediator.Verify(
            x => x.PublishAsync(
                It.Is<CommentEvent>(e =>
                    e.Username == comment.Username &&
                    e.Email == comment.Email &&
                    e.IPAddress == comment.IpAddress &&
                    e.PostTitle == comment.PostTitle &&
                    e.CommentContent == comment.CommentContent),
                It.IsAny<EventMediationSettings>(),
                It.Is<CancellationToken>(ct => ct == requestAbortedSource.Token)),
            Times.Once);
    }

    [Fact]
    public async Task Create_WhenCommandReturnsNull_ReturnsValidationProblem()
    {
        _commandMediator.SetResult<CreateCommentCommand, CommentDetailedItem?>(null);
        var controller = CreateController();

        var result = await controller.Create(Guid.NewGuid(), CreateCommentRequest());

        var problemResult = Assert.IsType<ObjectResult>(result);
        Assert.IsType<ValidationProblemDetails>(problemResult.Value);
        Assert.True(controller.ModelState.ContainsKey("postId"));
        Assert.Empty(_commandMediator.Commands.OfType<CreateActivityLogCommand>());
    }

    [Fact]
    public async Task Approval_WhenCommentExists_ReturnsOkAndWritesActivityLog()
    {
        var commentId = Guid.NewGuid();
        var controller = CreateController("admin", IPAddress.Parse("127.0.0.1"), "unit-test-agent");

        var result = await controller.Approval(commentId);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(commentId, okResult.Value);
        Assert.Equal(commentId, _commandMediator.Single<ToggleApprovalCommand>().CommentIds.Single());

        var activityCommand = _commandMediator.Single<CreateActivityLogCommand>();
        Assert.Equal(ActivityEvents.CommentApprovalToggled, activityCommand.EventKey);
        Assert.Equal("admin", activityCommand.ActorDisplayName);
        Assert.Equal(commentId.ToString(), activityCommand.TargetId);
        Assert.Equal($"Comment #{commentId}", activityCommand.TargetDisplayName);
        Assert.Equal("127.0.0.1", activityCommand.IpAddress);
        Assert.Equal("unit-test-agent", activityCommand.UserAgent);
        Assert.NotNull(activityCommand.Details);
        Assert.Equal(commentId, ActivityLogMetaDataAssert.Value<Guid>(activityCommand, "CommentId"));
    }

    [Fact]
    public async Task Approval_WhenCommandThrowsArgumentException_ReturnsNotFound()
    {
        var commentId = Guid.NewGuid();
        _commandMediator.SetException<ToggleApprovalCommand>(new ArgumentException("missing"));
        var controller = CreateController();

        var result = await controller.Approval(commentId);

        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal($"Comment with ID {commentId} not found.", notFoundResult.Value);
        Assert.Empty(_commandMediator.Commands.OfType<CreateActivityLogCommand>());
    }

    [Fact]
    public async Task Delete_WhenCommentsExist_ReturnsOkAndWritesActivityLog()
    {
        var commentIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var controller = CreateController("admin", IPAddress.Parse("127.0.0.1"), "unit-test-agent");

        var result = await controller.Delete(commentIds);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(commentIds, okResult.Value);
        Assert.Same(commentIds, _commandMediator.Single<DeleteCommentsCommand>().Ids);

        var activityCommand = _commandMediator.Single<CreateActivityLogCommand>();
        Assert.Equal(ActivityEvents.CommentDeleted, activityCommand.EventKey);
        Assert.Equal("admin", activityCommand.ActorDisplayName);
        Assert.Equal("2 comment(s)", activityCommand.TargetDisplayName);
        Assert.Equal("127.0.0.1", activityCommand.IpAddress);
        Assert.Equal("unit-test-agent", activityCommand.UserAgent);
        Assert.NotNull(activityCommand.Details);
        Assert.Same(commentIds, ActivityLogMetaDataAssert.Value<Guid[]>(activityCommand, "CommentIds"));
    }

    [Fact]
    public async Task Delete_WhenCommandThrowsArgumentException_ReturnsNotFound()
    {
        const string errorMessage = "missing comments";
        var commentIds = new[] { Guid.NewGuid() };
        _commandMediator.SetException<DeleteCommentsCommand>(new ArgumentException(errorMessage));
        var controller = CreateController();

        var result = await controller.Delete(commentIds);

        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal(errorMessage, notFoundResult.Value);
        Assert.Empty(_commandMediator.Commands.OfType<CreateActivityLogCommand>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task List_ReturnsPagedCommentsWithHtmlContent(bool? enableLinks)
    {
        var filter = new CommentFilter { Username = "reader" };
        var commentId = Guid.NewGuid();
        var createTimeUtc = DateTime.UtcNow.AddHours(-1);
        var replyTimeUtc = DateTime.UtcNow;
        var comments = new List<CommentDetailedItem>
        {
            new()
            {
                Id = commentId,
                Username = "reader",
                Email = "reader@example.com",
                CreateTimeUtc = createTimeUtc,
                CommentContent = "**Hello** [example](https://example.com)",
                IpAddress = "127.0.0.1",
                PostTitle = "Hello Post",
                IsApproved = true,
                Replies =
                [
                    new CommentReplyDigest
                    {
                        ReplyTimeUtc = replyTimeUtc,
                        ReplyContent = "**Reply** [example](https://example.com)"
                    }
                ]
            }
        };
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<ListCommentsQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(comments);
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<CountCommentsQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(12);
        var controller = CreateController();
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { EnableMarkdownLinks = enableLinks ?? false } });

        var result = await controller.List(2, 10, filter);

        _queryMediator.Verify(
            x => x.QueryAsync(
                It.Is<ListCommentsQuery>(query => query.PageIndex == 2 && query.PageSize == 10 && ReferenceEquals(query.Filter, filter)),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _queryMediator.Verify(
            x => x.QueryAsync(
                It.Is<CountCommentsQuery>(query => ReferenceEquals(query.Filter, filter)),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
        var pagedResult = okResult.Value;
        Assert.Equal(typeof(PagedResult<>), pagedResult.GetType().GetGenericTypeDefinition());
        Assert.Equal(2, pagedResult.GetType().GetProperty(nameof(PagedResult<object>.PageNumber))!.GetValue(pagedResult));
        Assert.Equal(10, pagedResult.GetType().GetProperty(nameof(PagedResult<object>.PageSize))!.GetValue(pagedResult));
        Assert.Equal(12, pagedResult.GetType().GetProperty(nameof(PagedResult<object>.TotalItemCount))!.GetValue(pagedResult));

        var items = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            pagedResult.GetType().GetProperty(nameof(PagedResult<object>.Items))!.GetValue(pagedResult));
        var item = Assert.Single(items.Cast<object>());
        Assert.Equal(commentId, item.GetType().GetProperty(nameof(CommentDetailedItem.Id))!.GetValue(item));
        Assert.Equal("reader", item.GetType().GetProperty(nameof(CommentDetailedItem.Username))!.GetValue(item));
        Assert.Contains("<strong>Hello</strong>", (string)item.GetType().GetProperty(nameof(CommentDetailedItem.CommentContent))!.GetValue(item)!);
        var replies = Assert.IsAssignableFrom<IEnumerable<object>>(item.GetType().GetProperty("Replies")!.GetValue(item));
        var reply = Assert.Single(replies);
        Assert.Equal("**Reply** [example](https://example.com)", reply.GetType().GetProperty(nameof(CommentReplyDigest.ReplyContent))!.GetValue(reply));
        Assert.Contains("<strong>Reply</strong>", (string)reply.GetType().GetProperty("ReplyContentHtml")!.GetValue(reply)!);
        var commentHtml = (string)item.GetType().GetProperty(nameof(CommentDetailedItem.CommentContent))!.GetValue(item)!;
        var replyHtml = (string)reply.GetType().GetProperty("ReplyContentHtml")!.GetValue(reply)!;
        foreach (var html in new[] { commentHtml, replyHtml })
        {
            if (enableLinks == true)
            {
                Assert.Contains("<a href=\"https://example.com\"", html);
            }
            else
            {
                Assert.Contains("[example](https://example.com)", html);
                Assert.DoesNotContain("<a", html);
            }
        }
    }

    [Fact]
    public async Task List_WhenFilterIsNull_UsesDefaultFilter()
    {
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<ListCommentsQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<CountCommentsQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        var controller = CreateController();

        var result = await controller.List();

        Assert.IsType<OkObjectResult>(result);
        _queryMediator.Verify(
            x => x.QueryAsync(
                It.Is<ListCommentsQuery>(query => query.PageIndex == 1 && query.PageSize == 5 && query.Filter != null),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _queryMediator.Verify(
            x => x.QueryAsync(
                It.Is<CountCommentsQuery>(query => query.Filter != null),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task List_InboxReturnsArticleLinkUnderTheApplicationPathBase()
    {
        var postId = Guid.NewGuid();
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<ListCommentsQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new CommentDetailedItem
            {
                Id = Guid.NewGuid(), PostId = postId, PostTitle = "Public article",
                PublicPostRoute = "2026/11/1/article", CommentContent = "Feedback", Replies = []
            }]);
        _queryMediator
            .Setup(x => x.QueryAsync(It.IsAny<CountCommentStatusesQuery>(), It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CommentStatusCounts(2, 1));
        var controller = CreateController(configureHttpContext: context => context.Request.PathBase = "/blog");

        var result = await controller.List(1, 1, new CommentFilter { Inbox = true, IsApproved = false });
        var response = System.Text.Json.JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var row = Assert.Single(response.GetProperty("items").EnumerateArray());
        Assert.Equal(postId, row.GetProperty("postId").GetGuid());
        Assert.Equal("/blog/post/2026/11/1/article", row.GetProperty("postUrl").GetString());
        Assert.Equal(1, response.GetProperty("totalItemCount").GetInt32());
        Assert.Equal(3, response.GetProperty("statusCounts").GetProperty("all").GetInt32());
    }

    [Fact]
    public async Task Reply_WhenCommentsDisabled_ReturnsForbid()
    {
        _blogConfig.Publish(_blogConfig.Capture() with { CommentSettings = _blogConfig.Capture().CommentSettings with { EnableComments = false } });
        var controller = CreateController();

        var result = await controller.Reply(Guid.NewGuid(), "Thanks");

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Reply_WhenCommentExists_ReturnsOkAndWritesActivityLog()
    {
        var commentId = Guid.NewGuid();
        var reply = new CommentReply
        {
            Id = Guid.NewGuid(),
            CommentId = commentId,
            Email = "reader@example.com",
            CommentContent = "Original",
            Title = "Hello Post",
            ReplyContent = "Thanks",
            ReplyContentHtml = "<p>Thanks</p>",
            ReplyTimeUtc = DateTime.UtcNow,
            RouteLink = "hello-post"
        };
        _commandMediator.SetResult<ReplyCommentCommand, ReplyCommentResult>(new(ReplyCommentOutcome.Saved, reply));
        var controller = CreateController("admin", IPAddress.Parse("127.0.0.1"), "unit-test-agent");

        var result = await controller.Reply(commentId, "Thanks");

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(reply, okResult.Value);
        var command = _commandMediator.Single<ReplyCommentCommand>();
        Assert.Equal(commentId, command.CommentId);
        Assert.Equal("Thanks", command.ReplyContent);

        var activityCommand = _commandMediator.Single<CreateActivityLogCommand>();
        Assert.Equal(ActivityEvents.CommentReplied, activityCommand.EventKey);
        Assert.Equal("admin", activityCommand.ActorDisplayName);
        Assert.Equal(reply.Title, activityCommand.TargetDisplayName);
        Assert.Equal(commentId.ToString(), activityCommand.TargetId);
        Assert.Equal("127.0.0.1", activityCommand.IpAddress);
        Assert.Equal("unit-test-agent", activityCommand.UserAgent);
        Assert.NotNull(activityCommand.Details);
        Assert.Equal(commentId, ActivityLogMetaDataAssert.Value<Guid>(activityCommand, "CommentId"));
        Assert.Equal(["CommentId"], activityCommand.Details.Keys.ToArray());
        _eventMediator.Verify(
            x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("reader@example.com", true, false)]
    [InlineData("reader@example.com", true, true)]
    [InlineData("", false, false)]
    public async Task Reply_WhenReplyEmailEnabled_OnlyPublishesOnceForNewReplyWithRecipient(string email, bool expectRecipient, bool replay)
    {
        var commentId = Guid.NewGuid();
        var reply = new CommentReply
        {
            Id = Guid.NewGuid(),
            CommentId = commentId,
            Email = email,
            CommentContent = "Original",
            Title = "Hello Post",
            ReplyContent = "Thanks",
            ReplyContentHtml = "<p>Thanks</p>",
            ReplyTimeUtc = DateTime.UtcNow,
            RouteLink = "hello-post"
        };
        _blogConfig.Publish(_blogConfig.Capture() with { NotificationSettings = _blogConfig.Capture().NotificationSettings with { SendEmailOnCommentReply = true } });
        _commandMediator.SetResult<ReplyCommentCommand, ReplyCommentResult>(new(
            replay ? ReplyCommentOutcome.AlreadySaved : ReplyCommentOutcome.Saved, reply));
        using var requestAbortedSource = new CancellationTokenSource();
        var controller = CreateController(
            "admin",
            configureHttpContext: httpContext => httpContext.RequestAborted = requestAbortedSource.Token);
        requestAbortedSource.Cancel();

        var result = await controller.Reply(commentId, "Thanks", reply.Id);

        Assert.Same(reply, Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(reply.Id, _commandMediator.Single<ReplyCommentCommand>().ReplyId);
        Assert.Equal(replay ? 0 : 1, _commandMediator.Commands.OfType<CreateActivityLogCommand>().Count());
        _eventMediator.Verify(
            x => x.PublishAsync(
                It.Is<CommentReplyEvent>(e =>
                    e.Email == reply.Email &&
                    e.CommentContent == reply.CommentContent &&
                    e.Title == reply.Title &&
                    e.ReplyContentHtml == reply.ReplyContentHtml &&
                    e.PostLink == "https://blog.example.com/post/hello-post"),
                It.IsAny<EventMediationSettings>(),
                CancellationToken.None),
            expectRecipient && !replay ? Times.Once() : Times.Never());
    }

    [Theory]
    [InlineData(ReplyCommentOutcome.NotFound, 404)]
    [InlineData(ReplyCommentOutcome.NotApproved, 409)]
    [InlineData(ReplyCommentOutcome.ReplyIdConflict, 409)]
    public async Task Reply_WhenRefused_DoesNotDispatchPostCommitEffects(ReplyCommentOutcome outcome, int status)
    {
        var commentId = Guid.NewGuid();
        _blogConfig.Publish(_blogConfig.Capture() with { NotificationSettings = _blogConfig.Capture().NotificationSettings with { SendEmailOnCommentReply = true } });
        _commandMediator.SetResult<ReplyCommentCommand, ReplyCommentResult>(new(outcome));
        var controller = CreateController();

        var result = await controller.Reply(commentId, "Thanks");

        Assert.Equal(status, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Empty(_commandMediator.Commands.OfType<CreateActivityLogCommand>());
        _eventMediator.Verify(
            x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private CommentController CreateController(
        string? username = null,
        IPAddress? remoteIpAddress = null,
        string? userAgent = null,
        Action<DefaultHttpContext>? configureHttpContext = null)
    {
        var options = new Mock<IOptionsMonitor<CommentSubmissionGuardOptions>>();
        options.SetupGet(value => value.CurrentValue).Returns(new CommentSubmissionGuardOptions());
        var controller = new CommentController(
            _commandMediator,
            _queryMediator.Object,
            _moderator.Object,
            _blogConfig,
            new CommentSubmissionGuard(options.Object),
            _eventMediator.Object,
            Mock.Of<ILogger<CommentController>>());
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("blog.example.com");

        if (!string.IsNullOrWhiteSpace(username))
        {
            httpContext.User = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.Name, username)], "TestAuth"));
        }

        if (remoteIpAddress is not null)
        {
            httpContext.Connection.RemoteIpAddress = remoteIpAddress;
        }

        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            httpContext.Request.Headers.UserAgent = userAgent;
        }

        configureHttpContext?.Invoke(httpContext);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        return controller;
    }

    private static CommentRequest CreateCommentRequest(string email = "reader@example.com") => new()
    {
        Username = "reader",
        Content = "Hello world",
        Email = email,
        Source = string.Empty
    };

    private sealed class RecordingCommandMediator : ICommandMediator
    {
        private readonly Dictionary<Type, object> _results = [];
        private readonly Dictionary<Type, Exception> _exceptions = [];

        public List<ICommand> Commands { get; } = [];
        public Action<ICommand>? BeforeResult { get; set; }

        public Task<MediationResult> TrySendAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(ICommand<TCommandResult> command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MediationDecision> EvaluateAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SendAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken)
        {
            Commands.Add(command);

            if (_exceptions.TryGetValue(command.GetType(), out var exception))
            {
                throw exception;
            }

            return Task.CompletedTask;
        }

        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? settings,
            CancellationToken cancellationToken)
        {
            Commands.Add(command);

            if (_exceptions.TryGetValue(command.GetType(), out var exception))
            {
                throw exception;
            }

            BeforeResult?.Invoke(command);
            return Task.FromResult((TCommandResult)_results[command.GetType()]);
        }

        public void SetResult<TCommand, TResult>(TResult result) where TCommand : ICommand<TResult>
        {
            _results[typeof(TCommand)] = result!;
        }

        public void SetException<TCommand>(Exception exception) where TCommand : ICommand
        {
            _exceptions[typeof(TCommand)] = exception;
        }

        public TCommand Single<TCommand>() where TCommand : ICommand
        {
            return Commands.OfType<TCommand>().Single();
        }
    }
}
