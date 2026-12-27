using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moonglade.Configuration;
using Moonglade.Data.Entities;
using Moonglade.Email;
using Moonglade.Web.Controllers;
using Moonglade.Webmention;
using Moq;
using System.Net;

namespace Moonglade.Web.Tests.Controllers;

public class MentionControllerTests
{
    private readonly BlogConfig _blogConfig = new(new BlogSettingsSnapshot
    {
        AdvancedSettings = new AdvancedSettings
        {
            EnableWebmention = true
        }
    });
    private readonly Mock<IQueryMediator> _queryMediator = new();
    private readonly Mock<IEventMediator> _eventMediator = new();
    private readonly RecordingCommandMediator _commandMediator = new();

    public MentionControllerTests()
    {
        _eventMediator
            .Setup(x => x.PublishAsync(It.IsAny<IEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task ReceiveWebmention_WhenWebmentionDisabled_ReturnsForbid()
    {
        _blogConfig.Publish(_blogConfig.Capture() with { AdvancedSettings = _blogConfig.Capture().AdvancedSettings with { EnableWebmention = false } });
        var controller = CreateController();

        var result = await controller.ReceiveWebmention("https://example.com/source", "https://example.com/target");

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_commandMediator.Commands);
    }

    [Theory]
    [InlineData("https://BLOG.example:443/base")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ReceiveWebmention_ForwardsCapturedCanonicalPrefix(string? prefix)
    {
        var controller = CreateController(configureHttpContext: context =>
        {
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("request.example");
        });
        var settings = _blogConfig.Capture();
        _blogConfig.Publish(settings with { SEOSettings = settings.SEOSettings with { CanonicalPrefix = prefix! } });
        _commandMediator.SetResult<ReceiveWebmentionCommand, WebmentionResponse>(new(WebmentionStatus.InvalidWebmentionRequest));

        await controller.ReceiveWebmention("https://source.example/post", "https://target.example/post/2024/1/15/test-post");

        Assert.Equal(prefix, _commandMediator.Single<ReceiveWebmentionCommand>().CanonicalPrefix);
    }

    [Fact]
    public async Task ReceiveWebmention_WhenSuccessful_ReturnsOkAndQueuesMentionEmail()
    {
        var mention = CreateMention();
        _commandMediator.SetResult<ReceiveWebmentionCommand, WebmentionResponse>(new(WebmentionStatus.Success)
        {
            MentionEntity = mention
        });
        using var requestAbortedSource = new CancellationTokenSource();
        var controller = CreateController(
            IPAddress.Parse("127.0.0.1"),
            httpContext => httpContext.RequestAborted = requestAbortedSource.Token);

        var result = await controller.ReceiveWebmention("https://source.example/post", "https://target.example/post");

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("Webmention received and verified.", okResult.Value);
        var command = _commandMediator.Single<ReceiveWebmentionCommand>();
        Assert.Equal("https://source.example/post", command.Source);
        Assert.Equal("https://target.example/post", command.Target);
        Assert.Equal("127.0.0.1", command.RemoteIp);
        _eventMediator.Verify(
            x => x.PublishAsync(
                It.Is<MentionEvent>(e =>
                    e.TargetPostTitle == mention.TargetPostTitle &&
                    e.Domain == mention.Domain &&
                    e.SourceIp == mention.SourceIp &&
                    e.SourceUrl == mention.SourceUrl &&
                    e.SourceTitle == mention.SourceTitle),
                It.IsAny<EventMediationSettings>(),
                It.Is<CancellationToken>(ct => ct == requestAbortedSource.Token)),
            Times.Once);
    }

    [Theory]
    [InlineData(WebmentionStatus.InvalidWebmentionRequest, typeof(BadRequestObjectResult), StatusCodes.Status400BadRequest, "Invalid webmention request.")]
    [InlineData(WebmentionStatus.ErrorSourceNotContainTargetUri, typeof(ConflictObjectResult), StatusCodes.Status409Conflict, "The source URI does not contain a link to the target URI.")]
    [InlineData(WebmentionStatus.SpamDetectedFakeNotFound, typeof(NotFoundObjectResult), StatusCodes.Status404NotFound, "The requested resource was not found.")]
    [InlineData(WebmentionStatus.ErrorTargetUriNotExist, typeof(ConflictObjectResult), StatusCodes.Status409Conflict, "Cannot retrieve post ID and title for the target URL.")]
    [InlineData(WebmentionStatus.ErrorWebmentionAlreadyRegistered, typeof(ConflictObjectResult), StatusCodes.Status409Conflict, "Webmention already registered.")]
    [InlineData(WebmentionStatus.SourceRateLimitExceeded, typeof(ObjectResult), StatusCodes.Status429TooManyRequests, "Webmention source rate limit exceeded.")]
    [InlineData(WebmentionStatus.GenericError, typeof(ObjectResult), StatusCodes.Status500InternalServerError, "An internal server error occurred.")]
    public async Task ReceiveWebmention_WhenCommandReturnsFailure_ReturnsMappedResult(
        WebmentionStatus status,
        Type resultType,
        int statusCode,
        string message)
    {
        _commandMediator.SetResult<ReceiveWebmentionCommand, WebmentionResponse>(new(status));
        var controller = CreateController();

        var result = await controller.ReceiveWebmention("https://source.example/post", "https://target.example/post");

        Assert.IsType(resultType, result);
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(statusCode, objectResult.StatusCode);
        Assert.Equal(message, objectResult.Value);
    }

    [Fact]
    public async Task ListMentions_GroupsUsingSearchAndSortBeforePaging()
    {
        var groups = new List<MentionGroup> { new() { Name = "example.org", Count = 12 } };
        _queryMediator.Setup(x => x.QueryAsync(
                It.Is<ListMentionGroupsQuery>(q => !q.ByPost && q.ByCount &&
                    q.Criteria.Search == "cloud" && q.Criteria.PageSize == 10),
                It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((groups, 1));

        var result = await CreateController().ListMentions(groupBy: "website", sortBy: "count", search: "cloud");

        var ok = Assert.IsType<OkObjectResult>(result);
        var page = Assert.IsType<PagedResult<MentionGroup>>(ok.Value);
        Assert.Equal(12, Assert.Single(page.Items).Count);
        Assert.Equal(1, page.TotalItemCount);
    }

    [Fact]
    public async Task ListMentions_ReturnsPagedMentionsAndClampsPaging()
    {
        var mentions = new List<MentionRow>
        {
            new MentionRow(Guid.NewGuid(), "example.org", "https://example.org", "Source", "127.0.0.1",
                Guid.NewGuid(), "Target", DateTime.UtcNow, null)
        };
        var startTimeUtc = DateTime.UtcNow.AddDays(-1);
        var endTimeUtc = DateTime.UtcNow;
        _queryMediator
            .Setup(x => x.QueryAsync(
                It.IsAny<ListMentionsQuery>(),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((mentions, 101));
        var controller = CreateController();

        var result = await controller.ListMentions(
            pageIndex: 0,
            pageSize: 200,
            domain: "source.example",
            sourceTitle: "Source",
            targetPostTitle: "Target",
            startTimeUtc: startTimeUtc,
            endTimeUtc: endTimeUtc,
            sortBy: "sourceTitle",
            sortDescending: false);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var pagedResult = Assert.IsType<PagedResult<MentionRow>>(okResult.Value);
        Assert.Same(mentions.Single(), pagedResult.Items.Single());
        Assert.Equal(1, pagedResult.PageNumber);
        Assert.Equal(100, pagedResult.PageSize);
        Assert.Equal(101, pagedResult.TotalItemCount);
        Assert.Equal(2, pagedResult.PageCount);
        _queryMediator.Verify(
            x => x.QueryAsync(
                It.Is<ListMentionsQuery>(query =>
                    query.PageIndex == 1 &&
                    query.PageSize == 100 &&
                    query.Domain == "source.example" &&
                    query.SourceTitle == "Source" &&
                    query.TargetPostTitle == "Target" &&
                    query.StartTimeUtc == startTimeUtc &&
                    query.EndTimeUtc == endTimeUtc &&
                    query.SortBy == "sourceTitle" &&
                    !query.SortDescending),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Delete_WhenIdsAreMissing_ReturnsBadRequest(int? idCount)
    {
        var ids = idCount.HasValue ? new List<Guid>() : null;
        var controller = CreateController();

        var result = await controller.Delete(ids);

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("No mention IDs provided.", badRequestResult.Value);
        Assert.Empty(_commandMediator.Commands);
    }

    [Fact]
    public async Task Delete_WhenIdsProvided_SendsDeleteCommandAndReturnsNoContent()
    {
        var ids = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };
        var controller = CreateController();

        var result = await controller.Delete(ids);

        Assert.IsType<NoContentResult>(result);
        Assert.Same(ids, _commandMediator.Single<DeleteMentionsCommand>().Ids);
    }

    [Fact]
    public async Task Clear_SendsClearCommandAndReturnsNoContent()
    {
        var controller = CreateController();

        var result = await controller.Clear();

        Assert.IsType<NoContentResult>(result);
        Assert.IsType<ClearMentionsCommand>(_commandMediator.Commands.Single());
    }

    private MentionController CreateController(
        IPAddress? remoteIpAddress = null,
        Action<DefaultHttpContext>? configureHttpContext = null)
    {
        var controller = new MentionController(
            _blogConfig,
            _queryMediator.Object,
            _eventMediator.Object,
            _commandMediator,
            Mock.Of<ILogger<MentionController>>());

        var httpContext = new DefaultHttpContext();
        if (remoteIpAddress is not null)
        {
            httpContext.Connection.RemoteIpAddress = remoteIpAddress;
        }

        configureHttpContext?.Invoke(httpContext);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        return controller;
    }

    private static MentionEntity CreateMention() => new()
    {
        Id = Guid.NewGuid(),
        Domain = "source.example",
        SourceUrl = "https://source.example/post",
        SourceTitle = "Source Post",
        SourceIp = "127.0.0.1",
        TargetPostId = Guid.NewGuid(),
        TargetPostTitle = "Target Post",
        PingTimeUtc = DateTime.UtcNow
    };

    private sealed class RecordingCommandMediator : ICommandMediator
    {
        private readonly Dictionary<Type, object> _results = [];

        public List<ICommand> Commands { get; } = [];

        public Task<MediationResult> TrySendAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(ICommand<TCommandResult> command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MediationDecision> EvaluateAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SendAsync(ICommand command, CommandMediationSettings? settings, CancellationToken cancellationToken)
        {
            Commands.Add(command);
            return Task.CompletedTask;
        }

        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? settings,
            CancellationToken cancellationToken)
        {
            Commands.Add(command);
            return Task.FromResult((TCommandResult)_results[command.GetType()]);
        }

        public void SetResult<TCommand, TResult>(TResult result) where TCommand : ICommand<TResult>
        {
            _results[typeof(TCommand)] = result!;
        }

        public TCommand Single<TCommand>() where TCommand : ICommand
        {
            return Commands.OfType<TCommand>().Single();
        }
    }
}
