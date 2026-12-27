using Edi.AspNetCore.Utils;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moq;

namespace Moonglade.Webmention.Tests;

public class ReceiveWebmentionCommandHandlerTests
{
    private const string Prefix = "https://myblog.com";
    private const string PostPath = "/post/2024/1/15/test-post";
    private const string Target = Prefix + PostPath;

    private readonly Mock<ILogger<ReceiveWebmentionCommandHandler>> _mockLogger;
    private readonly Mock<IMentionSourceInspector> _mockSourceInspector;
    private readonly Mock<IWebmentionSourceRateLimiter> _mockSourceRateLimiter;
    private readonly Mock<IPublicHttpUrlValidator> _mockUrlSafetyValidator;

    public ReceiveWebmentionCommandHandlerTests()
    {
        _mockLogger = new Mock<ILogger<ReceiveWebmentionCommandHandler>>();
        _mockSourceInspector = new Mock<IMentionSourceInspector>();
        _mockSourceRateLimiter = new Mock<IWebmentionSourceRateLimiter>();
        _mockSourceRateLimiter.Setup(x => x.TryAcquire(It.IsAny<Uri>())).Returns(true);
        _mockUrlSafetyValidator = new Mock<IPublicHttpUrlValidator>();
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    private static BlogDbContext CreateDbContext(PostStatus? status = PostStatus.Published, bool deleted = false)
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new BlogDbContext(options);
        if (status is null) return db;

        db.Post.Add(new PostEntity
        {
            Id = Guid.NewGuid(),
            Title = "Test Post Title",
            RouteLink = "2024/1/15/test-post",
            PostStatus = status.Value,
            IsDeleted = deleted,
            Slug = "test-post",
            ContentAbstract = "abstract",
            PostContent = "content",
            CommentEnabled = true,
            CreateTimeUtc = DateTime.UtcNow,
            ContentLanguageCode = "en-us",
            IsFeedIncluded = true,
            PubDateUtc = DateTime.UtcNow
        });
        db.SaveChanges();
        return db;
    }

    private ReceiveWebmentionCommandHandler CreateHandler(BlogDbContext db)
    {
        return new ReceiveWebmentionCommandHandler(
            _mockLogger.Object,
            _mockSourceInspector.Object,
            _mockSourceRateLimiter.Object,
            _mockUrlSafetyValidator.Object,
            db
        );
    }

    [Fact]
    public async Task HandleAsync_InvalidSourceUrl_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("invalid-url", Target, "192.168.1.1", Prefix);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(null, Target)]
    [InlineData("", Target)]
    [InlineData("   ", Target)]
    [InlineData("myblog.com", Target)]
    [InlineData("https://myblog.com/a b", Prefix + "/a%20b" + PostPath)]
    [InlineData("ftp://myblog.com", Target)]
    [InlineData("ftp://myblog.com", "ftp://myblog.com" + PostPath)]
    [InlineData("https://user@myblog.com", Target)]
    [InlineData(Prefix + "?query", Target)]
    [InlineData(Prefix + "#fragment", Target)]
    [InlineData(Prefix, "invalid-url")]
    [InlineData(Prefix, "ftp://myblog.com" + PostPath)]
    [InlineData(Prefix, "http://myblog.com:443" + PostPath)]
    [InlineData(Prefix, "https://myblog.com.example" + PostPath)]
    [InlineData("https://bücher.example", "https://bucher.example" + PostPath)]
    [InlineData(Prefix, Prefix + ":444" + PostPath)]
    [InlineData(Prefix, "https://user@myblog.com" + PostPath)]
    [InlineData(Prefix, Prefix + "/post")]
    [InlineData(Prefix, Prefix + "/post/2024/2/30/test-post")]
    [InlineData(Prefix, Prefix + "/post/1899/12/31/test-post")]
    [InlineData(Prefix, Prefix + "/post/2024/1/15/-slug")]
    [InlineData(Prefix, Prefix + "/post/2024/1/15/bad_slug")]
    [InlineData(Prefix, Prefix + "/post/2024/1/15/")]
    [InlineData(Prefix, Target + "/extra")]
    [InlineData(Prefix, Prefix + "/other" + PostPath)]
    [InlineData(Prefix + "/blog", Target)]
    [InlineData(Prefix + "/blog", Prefix + "/blogger" + PostPath)]
    [InlineData(Prefix + "/blog", Prefix + "/Blog" + PostPath)]
    public async Task HandleAsync_InvalidTargetUrl_ReturnsInvalidWebmentionRequest(string? prefix, string target)
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", target, "192.168.1.1", prefix);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        Assert.False(await db.Mention.AnyAsync(TestContext.Current.CancellationToken));
        _mockUrlSafetyValidator.VerifyNoOtherCalls();
        _mockSourceRateLimiter.VerifyNoOtherCalls();
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_LoopbackSourceUrl_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("http://localhost/source", Target, "192.168.1.1", Prefix);
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.Is<Uri>(uri => uri.Host == "localhost"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_DnsResolvedPrivateSourceUrl_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://internal.example/source", Target, "192.168.1.1", Prefix);
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.Is<Uri>(uri => uri.Host == "internal.example"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceRateLimiter.Verify(x => x.TryAcquire(It.IsAny<Uri>()), Times.Never);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PrivateIpSourceUrl_10Network_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("http://10.0.0.1/source", Target, "192.168.1.1", Prefix);
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.Is<Uri>(uri => uri.Host == "10.0.0.1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PrivateIpSourceUrl_172Network_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("http://172.16.0.1/source", Target, "192.168.1.1", Prefix);
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.Is<Uri>(uri => uri.Host == "172.16.0.1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PrivateIpSourceUrl_192Network_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("http://192.168.1.100/source", Target, "192.168.1.1", Prefix);
        _mockUrlSafetyValidator
            .Setup(x => x.IsPublicHttpUrlAsync(It.Is<Uri>(uri => uri.Host == "192.168.1.100"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_NonHttpScheme_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("ftp://example.com/source", Target, "192.168.1.1", Prefix);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_ExamineSourceReturnsNull_ReturnsInvalidWebmentionRequest()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((MentionRequest)null!);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.InvalidWebmentionRequest, result.Status);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync("https://example.com/source", Target), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_SourceRateLimitExceeded_ReturnsSourceRateLimitExceeded()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);
        _mockSourceRateLimiter.Setup(x => x.TryAcquire(It.IsAny<Uri>())).Returns(false);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.SourceRateLimitExceeded, result.Status);
        _mockSourceRateLimiter.Verify(x => x.TryAcquire(It.Is<Uri>(uri => uri.Host == "example.com")), Times.Once);
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_SourceDoesNotContainTarget_ReturnsErrorSourceNotContainTargetUri()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = "https://example.com/source",
            TargetUrl = Target,
            Title = "Test Title",
            ContainsHtml = false,
            SourceHasTarget = false
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.ErrorSourceNotContainTargetUri, result.Status);
    }

    [Fact]
    public async Task HandleAsync_ContainsHtml_ReturnsSpamDetectedFakeNotFound()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = "https://example.com/source",
            TargetUrl = Target,
            Title = "Test Title",
            ContainsHtml = true,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.SpamDetectedFakeNotFound, result.Status);
    }

    [Theory]
    [InlineData(1, WebmentionStatus.ErrorTargetUriNotExist)]
    [InlineData(127, WebmentionStatus.ErrorTargetUriNotExist)]
    [InlineData(128, WebmentionStatus.ErrorTargetUriNotExist)]
    [InlineData(129, WebmentionStatus.InvalidWebmentionRequest)]
    [InlineData(130, WebmentionStatus.InvalidWebmentionRequest)]
    public async Task HandleAsync_PostRouteBoundaries_DistinguishesMissingFromInvalid(int length, WebmentionStatus expected)
    {
        using var db = CreateDbContext();
        var target = $"{Prefix}/post/1900/1/1/{new string('a', length)}";
        var command = new ReceiveWebmentionCommand("https://example.com/source", target, "192.168.1.1", Prefix);

        var result = await CreateHandler(db).HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        Assert.False(await db.Mention.AnyAsync(TestContext.Current.CancellationToken));
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(PostStatus.Draft, false)]
    [InlineData(PostStatus.Published, true)]
    public async Task HandleAsync_TargetPostNotFound_ReturnsErrorTargetUriNotExist(PostStatus? status, bool deleted)
    {
        using var db = CreateDbContext(status, deleted);
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.ErrorTargetUriNotExist, result.Status);
        Assert.False(await db.Mention.AnyAsync(TestContext.Current.CancellationToken));
        _mockSourceInspector.Verify(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_DuplicateMention_ReturnsErrorWebmentionAlreadyRegistered()
    {
        using var db = CreateDbContext();
        var postId = db.Post.Local.Single().Id;

        // Seed existing duplicate mention
        db.Mention.Add(new MentionEntity
        {
            Id = Guid.NewGuid(),
            Domain = "example.com",
            SourceUrl = "https://example.com/source",
            SourceTitle = "Test Title",
            SourceIp = "192.168.1.1",
            TargetPostId = postId,
            PingTimeUtc = DateTime.UtcNow,
            TargetPostTitle = "Test Post Title"
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = "https://example.com/source",
            TargetUrl = Target,
            Title = "Test Title",
            ContainsHtml = false,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.ErrorWebmentionAlreadyRegistered, result.Status);
    }

    [Theory]
    [InlineData(Prefix, Target)]
    [InlineData(Prefix, Prefix + "/Post/2024/1/15/test-post")]
    [InlineData(Prefix + "/Blog", Prefix + "/Blog/POST/2024/1/15/test-post")]
    [InlineData("https://MYBLOG.com:443/blog", Prefix + "/blog/post/2024/01/15/Test-Post/?ref=source#reply")]
    [InlineData("https://bücher.example/blog", "https://xn--bcher-kva.example/blog" + PostPath)]
    [InlineData("http://myblog.com:8080/blog/", "http://myblog.com:8080/blog" + PostPath)]
    public async Task HandleAsync_ValidWebmention_CreatesAndReturnsSuccess(string prefix, string target)
    {
        using var db = CreateDbContext();
        var postId = db.Post.Local.Single().Id;

        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", target, "203.0.113.1", prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = "https://example.com/source",
            TargetUrl = target,
            Title = "Source Page Title",
            ContainsHtml = false,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync("https://example.com/source", target))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.Success, result.Status);
        Assert.NotNull(result.MentionEntity);
        Assert.Equal("https://example.com/source", result.MentionEntity.SourceUrl);
        Assert.Equal("Source Page Title", result.MentionEntity.SourceTitle);
        Assert.Equal(postId, result.MentionEntity.TargetPostId);
        Assert.Equal("Test Post Title", result.MentionEntity.TargetPostTitle);
        Assert.Equal("203.0.113.1", result.MentionEntity.SourceIp);
        Assert.Equal("example.com", result.MentionEntity.Domain);
        Assert.NotEqual(Guid.Empty, result.MentionEntity.Id);

        // Verify it was persisted
        var saved = await db.Mention.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(postId, saved.TargetPostId);
        Assert.Equal(result.MentionEntity.Id, saved.Id);
    }

    [Fact]
    public async Task HandleAsync_ExceptionThrown_ReturnsGenericError()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "192.168.1.1", Prefix);

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ThrowsAsync(new Exception("Test exception"));

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.GenericError, result.Status);
    }

    [Theory]
    [InlineData("http://example.com/source")]
    [InlineData("https://example.com/source")]
    public async Task HandleAsync_ValidHttpAndHttpsSchemes_ProcessesCorrectly(string sourceUrl)
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand(sourceUrl, Target, "203.0.113.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = sourceUrl,
            TargetUrl = Target,
            Title = "Source Page Title",
            ContainsHtml = false,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.Success, result.Status);
        Assert.NotNull(result.MentionEntity);
    }

    [Fact]
    public async Task HandleAsync_ValidWebmention_SetsCorrectPingTime()
    {
        using var db = CreateDbContext();
        var beforeTest = DateTime.UtcNow.AddSeconds(-1);

        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand("https://example.com/source", Target, "203.0.113.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = "https://example.com/source",
            TargetUrl = Target,
            Title = "Source Page Title",
            ContainsHtml = false,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);
        var afterTest = DateTime.UtcNow.AddSeconds(1);

        Assert.Equal(WebmentionStatus.Success, result.Status);
        Assert.NotNull(result.MentionEntity);
        Assert.True(result.MentionEntity.PingTimeUtc >= beforeTest);
        Assert.True(result.MentionEntity.PingTimeUtc <= afterTest);
    }

    [Theory]
    [InlineData("http://172.15.0.1/source")]   // Just outside 172.16.0.0/12 range
    [InlineData("http://172.32.0.1/source")]   // Just outside 172.16.0.0/12 range
    [InlineData("http://11.0.0.1/source")]     // Just outside 10.0.0.0/8 range
    [InlineData("http://192.167.1.1/source")]  // Just outside 192.168.0.0/16 range
    [InlineData("http://192.169.1.1/source")]  // Just outside 192.168.0.0/16 range
    public async Task HandleAsync_PublicIpAddresses_ProcessesCorrectly(string sourceUrl)
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var command = new ReceiveWebmentionCommand(sourceUrl, Target, "203.0.113.1", Prefix);

        var mentionRequest = new MentionRequest
        {
            SourceUrl = sourceUrl,
            TargetUrl = Target,
            Title = "Source Page Title",
            ContainsHtml = false,
            SourceHasTarget = true
        };

        _mockSourceInspector.Setup(x => x.ExamineSourceAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(mentionRequest);

        var result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.Equal(WebmentionStatus.Success, result.Status);
    }
}
