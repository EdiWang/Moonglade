using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moonglade.ActivityLog;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Data.DTO;
using Moonglade.Data.Entities;
using Moonglade.Features.Category;
using Moonglade.Features.Post;
using Moonglade.Web.Commands;
using Moonglade.Web.Controllers;
using Moonglade.Web.Models;
using Moonglade.Web.Tests.TestSupport;
using Moq;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace Moonglade.Web.Tests.Controllers;

public class PostControllerTests
{
    [Fact]
    public async Task PostTools_SearchAcrossStatusesAndEditOnlyPublishedMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var now = DateTime.UtcNow;
        PostEntity Create(PostStatus status, string slug) => new()
        {
            Id = Guid.NewGuid(),
            Title = "Cloud",
            Slug = slug,
            PostStatus = status,
            CreateTimeUtc = now,
            PubDateUtc = status == PostStatus.Published ? now : null,
            RouteLink = $"2026/1/1/{slug}",
            ContentType = "markdown",
            PostContent = "**Original**"
        };
        var post = Create(PostStatus.Published, "storage");
        var draft = Create(PostStatus.Draft, "draft-storage");
        var deleted = Create(PostStatus.Published, "removed-storage");
        deleted.IsDeleted = true;
        var scheduled = Create(PostStatus.Draft, "future-storage");
        scheduled.ScheduledPublishTimeUtc = now.AddDays(1);
        db.Post.AddRange(post, draft, deleted, scheduled, Create(PostStatus.Published, "other"));
        db.Category.Add(new CategoryEntity { Id = 100, Slug = "cloud", DisplayName = "Cloud" });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "collaborator");
        using var token = await client.GetAsync("/test/antiforgery", ct);
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));

        var matches = await client.GetFromJsonAsync<QuickOpenPost[]>("/api/post/quick-open?search=cloud%20STORAGE", ct);
        Assert.Equal([PostStatus.Draft, PostStatus.Draft, PostStatus.Published], matches!.Select(m => m.Status).Order());
        var links = await client.GetFromJsonAsync<QuickOpenPost[]>(
            "/api/post/quick-open?publishedOnly=true&search=cloud%20STORAGE", ct);
        Assert.Equal(post.Id, Assert.Single(links!).Id);
        var timed = Assert.Single(matches!, m => m.Id == scheduled.Id);
        Assert.Equal(PostStatus.Draft, timed.Status);
        Assert.Equal(scheduled.ScheduledPublishTimeUtc, timed.ScheduledPublishTimeUtc);
        Assert.Null(Assert.Single(matches!, m => m.Id == draft.Id).ScheduledPublishTimeUtc);
        using var preview = await client.PostAsync($"/api/post/{post.Id}/preview", null, ct);
        preview.EnsureSuccessStatusCode();
        Assert.Equal("text/html", preview.Content.Headers.ContentType?.MediaType);
        Assert.True(preview.Headers.CacheControl?.NoStore);
        Assert.Contains("Original", await preview.Content.ReadAsStringAsync(ct));
        using var excluded = await client.PostAsync($"/api/post/{deleted.Id}/preview", null, ct);
        Assert.Equal(HttpStatusCode.NotFound, excluded.StatusCode);

        using var draftPreview = await client.PostAsync($"/api/post/drafts/{draft.Id}/preview", null, ct);
        draftPreview.EnsureSuccessStatusCode();
        Assert.True(draftPreview.Headers.CacheControl?.NoStore);
        Assert.Contains("<strong>Original</strong>", await draftPreview.Content.ReadAsStringAsync(ct));
        using var wrongStatus = await client.PostAsync($"/api/post/drafts/{post.Id}/preview", null, ct);
        Assert.Equal(HttpStatusCode.NotFound, wrongStatus.StatusCode);
        using var wrongRoute = await client.PostAsync($"/api/post/{draft.Id}/preview", null, ct);
        Assert.Equal(HttpStatusCode.NotFound, wrongRoute.StatusCode);
        using var counts = await client.PostAsJsonAsync("/api/post/drafts/word-counts", new[] { draft.Id, post.Id, deleted.Id }, ct);
        counts.EnsureSuccessStatusCode();
        Assert.True(counts.Headers.CacheControl?.NoStore);
        var count = Assert.Single((await counts.Content.ReadFromJsonAsync<Dictionary<Guid, int>>(ct))!);
        Assert.Equal(draft.Id, count.Key);
        Assert.Equal(1, count.Value);
        using var oversized = await client.PostAsJsonAsync("/api/post/drafts/word-counts", new Guid[25], ct);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);

        async Task Patch(Guid id, QuickPostChanges changes, HttpStatusCode expected)
        {
            using var response = await client.PatchAsJsonAsync($"/api/post/{id}/metadata", changes, ct);
            Assert.Equal(expected, response.StatusCode);
        }

        foreach (var excludedId in new[] { draft.Id, deleted.Id, Guid.NewGuid() })
        {
            using var unavailable = await client.GetAsync($"/api/post/{excludedId}/metadata", ct);
            Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
        }

        var invalidEdit = new PostEditRequest
        {
            PostId = post.Id,
            Title = "Edited",
            Slug = post.Slug,
            Abstract = "Summary",
            EditorContent = "Changed",
            ContentType = "markdown",
            LanguageCode = "en-US",
            PostStatus = PostStatus.Published,
            Tags = "Valid,invalid!"
        };
        foreach (var id in new[] { post.Id, Guid.Empty })
        {
            invalidEdit.PostId = id;
            invalidEdit.PostStatus = id == Guid.Empty ? PostStatus.Draft : PostStatus.Published;
            invalidEdit.Action = id == Guid.Empty ? PostSaveAction.Publish : PostSaveAction.Save;
            using var invalid = await client.PostAsJsonAsync("/api/post/createoredit", invalidEdit, ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.NotEmpty((await invalid.Content.ReadFromJsonAsync<ProblemDetails>(ct))!.Detail!);
        }
        Assert.Equal(5, await db.Post.CountAsync(ct));
        Assert.Equal(post.Title, (await db.Post.AsNoTracking().SingleAsync(p => p.Id == post.Id, ct)).Title);

        await Patch(draft.Id, new(Featured: true), HttpStatusCode.Conflict);
        await Patch(post.Id, new([999], ["New"]), HttpStatusCode.Conflict);
        await Patch(post.Id, new(Tags: Enumerable.Repeat("Azure", 11).ToArray()), HttpStatusCode.BadRequest);
        await Patch(post.Id, new(Tags: ["invalid!"]), HttpStatusCode.BadRequest);
        await Patch(post.Id, new(Tags: ["+++++++"]), HttpStatusCode.BadRequest);
        Assert.Empty(await db.Tag.ToListAsync(ct));
        await Patch(post.Id, new([100], ["Azure", "azure"], true, true), HttpStatusCode.NoContent);
        await Patch(post.Id, new([100], ["Azure"], true, true), HttpStatusCode.NoContent);
        using var metadata = await client.GetAsync($"/api/post/{post.Id}/metadata", ct);
        metadata.EnsureSuccessStatusCode();
        Assert.True(metadata.Headers.CacheControl?.NoStore);
        var detail = await metadata.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(post.Id, detail.GetProperty("id").GetGuid());
        Assert.Equal(post.Title, detail.GetProperty("title").GetString());
        Assert.Equal(100, Assert.Single(detail.GetProperty("categoryIds").EnumerateArray()).GetInt32());
        Assert.Equal("Azure", Assert.Single(detail.GetProperty("tags").EnumerateArray()).GetString());
        Assert.True(detail.GetProperty("featured").GetBoolean());
        Assert.True(detail.GetProperty("outdated").GetBoolean());
        Assert.Equal(6, detail.EnumerateObject().Count());

        await Patch(post.Id, new(Featured: false), HttpStatusCode.NoContent);
        var saved = await db.Post.AsNoTracking().Include(p => p.Tags).Include(p => p.PostCategory).SingleAsync(p => p.Id == post.Id, ct);
        Assert.Equal("azure", Assert.Single(saved.Tags).NormalizedName);
        Assert.Equal(100, Assert.Single(saved.PostCategory).CategoryId);
        Assert.True(saved.IsOutdated);
        Assert.False(saved.IsFeatured);
        Assert.Equal(post.PostContent, saved.PostContent);
        Assert.Equal(post.RouteLink, saved.RouteLink);
        Assert.Equal(post.PubDateUtc, saved.PubDateUtc);
        Assert.Equal(2, await db.ActivityLog.CountAsync(ct));
        await Patch(post.Id, new([], []), HttpStatusCode.NoContent);
        Assert.Empty(await db.PostCategory.ToListAsync(ct));
        Assert.Empty(await db.PostTag.ToListAsync(ct));
        Assert.Single(await db.Tag.ToListAsync(ct));
    }

    [Fact]
    public async Task BulkPost_ValidatesTargetsAndLogsOnlyChangedPublishedPosts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var id = Guid.NewGuid();
        var draft = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.Post.AddRange(
            new PostEntity { Id = id, Title = "Post", PostStatus = PostStatus.Published, PubDateUtc = now, CreateTimeUtc = now },
            new PostEntity { Id = draft, Title = "Draft", PostStatus = PostStatus.Draft, CreateTimeUtc = now });
        db.Category.Add(new CategoryEntity { Id = 100, Slug = "cloud", DisplayName = "Cloud" });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "collaborator");
        using var token = await client.GetAsync("/test/antiforgery", ct);
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));

        async Task Send(BulkPostCommand command, HttpStatusCode expected)
        {
            using var response = await client.PostAsJsonAsync("/api/post/bulk", command, ct);
            Assert.Equal(expected, response.StatusCode);
        }

        await Send(new([], BulkPostAction.Recycle), HttpStatusCode.BadRequest);
        await Send(new(Enumerable.Repeat(id, 101).ToArray(), BulkPostAction.Recycle), HttpStatusCode.BadRequest);
        await Send(new([id], BulkPostAction.AddCategories, Enumerable.Repeat(100, 101).ToArray()), HttpStatusCode.BadRequest);
        await Send(new([id], null, [100]), HttpStatusCode.BadRequest);
        await Send(new([id], BulkPostAction.Recycle, [100]), HttpStatusCode.BadRequest);
        await Send(new([id], BulkPostAction.AddTags, []), HttpStatusCode.BadRequest);
        await Send(new([id, draft], BulkPostAction.Recycle), HttpStatusCode.Conflict);
        await Send(new([id], BulkPostAction.AddCategories, [100, 999]), HttpStatusCode.Conflict);
        Assert.Empty(await db.ActivityLog.ToListAsync(ct));
        Assert.Empty(await db.PostCategory.ToListAsync(ct));
        await Send(new([id], BulkPostAction.AddCategories, [100]), HttpStatusCode.OK);
        await Send(new([id], BulkPostAction.AddCategories, [100]), HttpStatusCode.OK);
        using var list = await client.GetAsync("/api/post/list?categoryId=100&featured=false", ct);
        list.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
        Assert.Equal("Cloud", json.RootElement.GetProperty("items")[0].GetProperty("categories")[0].GetString());

        await Send(new([id], BulkPostAction.Recycle), HttpStatusCode.OK);
        Assert.True(await db.Post.AnyAsync(p => p.Id == id && p.IsDeleted, ct));
        Assert.False(await db.Post.AnyAsync(p => p.Id == draft && p.IsDeleted, ct));
        Assert.Equal(2, await db.ActivityLog.CountAsync(ct));
    }

    [Theory]
    [InlineData(2_000, HttpStatusCode.OK)]
    [InlineData(2_001, HttpStatusCode.BadRequest)]
    public async Task List_EnforcesThePageLimit(int pageIndex, HttpStatusCode expectedStatus)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            additionalControllers: [typeof(PostController)]);
        using (var scope = fixture.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            db.Post.Add(new PostEntity
            {
                Id = Guid.NewGuid(),
                Title = "Published post",
                Slug = "published-post",
                PostStatus = PostStatus.Published,
                CreateTimeUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                PubDateUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });
            await db.SaveChangesAsync(ct);
        }

        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        using var response = await client.GetAsync($"/api/post/list?pageIndex={pageIndex}&pageSize=4", ct);
        Assert.Equal(expectedStatus, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (expectedStatus == HttpStatusCode.BadRequest)
        {
            Assert.True(json.RootElement.GetProperty("errors").TryGetProperty("pageIndex", out _));
            return;
        }

        Assert.Equal(pageIndex, json.RootElement.GetProperty("pageNumber").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("totalItemCount").GetInt32());
        Assert.Empty(json.RootElement.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("recycle", ActivityEvents.PostDeleted)]
    [InlineData("publish", ActivityEvents.PostPublished)]
    [InlineData("unpublish", ActivityEvents.PostUnpublished)]
    public async Task StateChange_DispatchesFeatureCommandThenActivityLog(
        string operation, string eventKey)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var commands = new List<(ICommand Command, CancellationToken Token)>();
        var commandMediator = new Mock<ICommandMediator>();
        commandMediator
            .Setup(mediator => mediator.SendAsync(
                It.IsAny<ICommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .Callback<ICommand, CommandMediationSettings, CancellationToken>((command, _, token) => commands.Add((command, token)))
            .Returns(Task.CompletedTask);
        var controller = CreateStateChangeController(commandMediator.Object);
        controller.HttpContext.RequestAborted = request.Token;
        var postId = Guid.NewGuid();

        var result = await InvokeStateChangeAsync(controller, operation, postId);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(2, commands.Count);
        ICommand expectedCommand = operation switch
        {
            "recycle" => new DeletePostCommand(postId, SoftDelete: true),
            "publish" => new PublishPostCommand(postId),
            "unpublish" => new UnpublishPostCommand(postId),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        Assert.Equal(expectedCommand, commands[0].Command);
        Assert.Equal(request.Token, commands[0].Token);
        Assert.Equal(CancellationToken.None, commands[1].Token);
        var activity = Assert.IsType<CreateActivityLogCommand>(commands[1].Command);
        Assert.Equal(eventKey, activity.EventKey);
        Assert.Equal($"Post #{postId}", activity.TargetDisplayName);
        Assert.Equal(postId.ToString(), activity.TargetId);
        Assert.Equal(ActivityActorKind.Administrator, activity.ActorKind);
        Assert.Equal("admin", activity.ActorDisplayName);
        Assert.Equal("192.0.2.1", activity.IpAddress);
        Assert.Equal("post-controller-test", activity.UserAgent);
        var metadata = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(activity.Details);
        Assert.Equal(postId, Assert.Single(metadata).Value);
        Assert.True(metadata.ContainsKey("PostId"));
    }

    [Theory]
    [InlineData("recycle")]
    [InlineData("publish")]
    [InlineData("unpublish")]
    public async Task StateChange_FeatureCommandFails_DoesNotWriteSuccessActivity(string operation)
    {
        var commandMediator = new Mock<ICommandMediator>();
        var failure = new InvalidOperationException("Write failed.");
        commandMediator
            .Setup(mediator => mediator.SendAsync(
                It.IsAny<ICommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
        var controller = CreateStateChangeController(commandMediator.Object);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeStateChangeAsync(controller, operation, Guid.NewGuid()));

        Assert.Same(failure, exception);
        commandMediator.Verify(mediator => mediator.SendAsync(
            It.IsAny<CreateActivityLogCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StateChange_WhenActivityDispatchFails_PreservesSuccessfulBusinessResponse()
    {
        var commandMediator = new Mock<ICommandMediator>();
        commandMediator.Setup(mediator => mediator.SendAsync(
                It.IsAny<ICommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var failure = new InvalidOperationException("Audit unavailable.");
        commandMediator.Setup(mediator => mediator.SendAsync(
                It.IsAny<CreateActivityLogCommand>(), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
        var controller = CreateStateChangeController(commandMediator.Object);
        var postId = Guid.NewGuid();

        Assert.IsType<NoContentResult>(await controller.Publish(postId));

        commandMediator.Verify(mediator => mediator.SendAsync(
            It.Is<PublishPostCommand>(command => command.Id == postId), It.IsAny<CommandMediationSettings>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetMeta_IntegerCategoryIds_SerializesExactNumericIdsAndNames()
    {
        var queryMediator = new Mock<IQueryMediator>();
        queryMediator.Setup(mediator => mediator.QueryAsync(It.IsAny<ListCategoriesQuery>(),
                It.IsAny<QueryMediationSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new CategoryEntity { Id = 100, DisplayName = "Cloud", Slug = "cloud", Note = "Cloud" },
                new CategoryEntity { Id = 101, DisplayName = "Cloud", Slug = "other", Note = "Other" }
            ]);
        var controller = new PostController(Mock.Of<ICommandMediator>(), queryMediator.Object,
            new BlogConfig(), Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.GetMeta(Options.Create(new RequestLocalizationOptions()), new Moonglade.Web.Tests.TestSupport.TestOwnerProfileReader());
        var metadata = Assert.IsType<PostEditorMeta>(Assert.IsType<OkObjectResult>(result).Value);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(metadata, JsonSerializerOptions.Web));
        var categories = document.RootElement.GetProperty("categories").EnumerateArray().ToArray();
        Assert.Equal([100, 101], categories.Select(category => category.GetProperty("id").GetInt32()).ToArray());
        Assert.All(categories, category => Assert.Equal(JsonValueKind.Number, category.GetProperty("id").ValueKind));
        Assert.Equal(["Cloud", "Cloud"], categories.Select(category => category.GetProperty("displayName").GetString()).ToArray());
    }

    [Fact]
    public async Task GetPost_SerializesCategorySelectionAndPreservesPostGuidAndAbstract()
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var postId = Guid.NewGuid();
        const string contentAbstract = "First\u00A0\u2026 second\u00A0\u2026";
        var post = new PostEntity { Id = postId, Title = "Categorized article", Slug = "article", PostContent = "Content", ContentAbstract = contentAbstract };
        post.PostCategory.Add(new PostCategoryEntity { PostId = postId, CategoryId = 101 });
        post.PostCategory.Add(new PostCategoryEntity { PostId = postId, CategoryId = 100 });
        var queryMediator = new Mock<IQueryMediator>();
        queryMediator.Setup(mediator => mediator.QueryAsync(It.Is<GetPostByIdQuery>(query => query.Id == postId),
            It.IsAny<QueryMediationSettings>(), request.Token)).ReturnsAsync(post);
        var controller = new PostController(Mock.Of<ICommandMediator>(), queryMediator.Object,
            new BlogConfig(), Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        controller.HttpContext.RequestAborted = request.Token;

        var result = await controller.GetPost(postId);
        var detail = Assert.IsType<PostEditDetail>(Assert.IsType<OkObjectResult>(result).Value);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(detail, JsonSerializerOptions.Web));
        Assert.Equal(postId, document.RootElement.GetProperty("postId").GetGuid());
        Assert.Equal([100, 101], document.RootElement.GetProperty("selectedCatIds")
            .EnumerateArray().Select(id => id.GetInt32()).Order().ToArray());
        Assert.Equal("Categorized article", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(contentAbstract, document.RootElement.GetProperty("contentAbstract").GetString());
    }

    [Fact]
    public async Task GetMeta_UsesCurrentDefaultEditorWithoutRestart()
    {
        var blogConfig = new BlogConfig();
        var queryMediator = new Mock<IQueryMediator>();
        queryMediator
            .Setup(mediator => mediator.QueryAsync(
                It.IsAny<ListCategoriesQuery>(),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var controller = new PostController(
            Mock.Of<ICommandMediator>(),
            queryMediator.Object,
            blogConfig,
            Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var localizationOptions = Options.Create(new RequestLocalizationOptions());

        var initialResult = await controller.GetMeta(localizationOptions, new Moonglade.Web.Tests.TestSupport.TestOwnerProfileReader());
        var initialMeta = Assert.IsType<PostEditorMeta>(Assert.IsType<OkObjectResult>(initialResult).Value);
        Assert.Equal("html", initialMeta.EditorChoice);

        blogConfig.Publish(blogConfig.Capture() with { ContentSettings = new ContentSettings { DefaultEditor = EditorChoice.Markdown } });

        var updatedResult = await controller.GetMeta(localizationOptions, new Moonglade.Web.Tests.TestSupport.TestOwnerProfileReader());
        var updatedMeta = Assert.IsType<PostEditorMeta>(Assert.IsType<OkObjectResult>(updatedResult).Value);
        Assert.Equal("markdown", updatedMeta.EditorChoice);
    }

    [Fact]
    public void PostEditRequest_NullLastModifiedUtc_DeserializesAsNoPreviousSave()
    {
        const string json = """{"lastModifiedUtc":null}""";

        var request = JsonSerializer.Deserialize<PostEditRequest>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(request);
        Assert.Null(request.LastModifiedUtc);
    }

    [Fact]
    public async Task GetPost_UtcTimestamps_SerializesExplicitUtcDesignators()
    {
        var postId = Guid.NewGuid();
        var publishDateUtc = new DateTime(2026, 8, 15, 1, 2, 3, DateTimeKind.Utc);
        var scheduledPublishTimeUtc = publishDateUtc.AddDays(1);
        var lastModifiedUtc = publishDateUtc.AddMinutes(5).AddTicks(1_234_567);
        var queryMediator = new Mock<IQueryMediator>();
        queryMediator
            .Setup(mediator => mediator.QueryAsync(
                It.Is<GetPostByIdQuery>(query => query.Id == postId),
                It.IsAny<QueryMediationSettings>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PostEntity
            {
                Id = postId,
                Title = "UTC post",
                Slug = "utc-post",
                PostContent = "Content",
                ContentType = "markdown",
                PubDateUtc = publishDateUtc,
                ScheduledPublishTimeUtc = scheduledPublishTimeUtc,
                LastModifiedUtc = lastModifiedUtc
            });
        var controller = new PostController(
            Mock.Of<ICommandMediator>(),
            queryMediator.Object,
            new BlogConfig(),
            Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.GetPost(postId);

        var response = Assert.IsType<PostEditDetail>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(lastModifiedUtc, response.LastModifiedUtc);
        Assert.Equal("markdown", response.ContentType);

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"publishDate\":\"2026-08-15T01:02:03Z\"", json);
        Assert.Contains("\"scheduledPublishTimeUtc\":\"2026-08-16T01:02:03Z\"", json);
        Assert.Contains("\"lastModifiedUtc\":\"2026-08-15T01:07:03.1234567Z\"", json);
    }

    [Fact]
    public async Task CreateOrEdit_ScheduleValidationFailure_ReturnsLocalizedValidationProblem()
    {
        const string localizedMessage = "Choose another local time.";
        var commandMediator = new Mock<ICommandMediator>(MockBehavior.Strict);
        var localizer = new Mock<IStringLocalizer<Program>>();
        localizer
            .Setup(value => value[ScheduledPublishValidationMessages.InvalidLocalTime])
            .Returns(new LocalizedString(
                ScheduledPublishValidationMessages.InvalidLocalTime,
                localizedMessage));
        var controller = new PostController(
            commandMediator.Object,
            Mock.Of<IQueryMediator>(),
            new BlogConfig(),
            localizer.Object, Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("example.com");

        var result = await controller.CreateOrEdit(new PostEditRequest
        {
            PostStatus = PostStatus.Draft,
            Action = PostSaveAction.Schedule,
            ScheduledPublishLocalTime = new DateTime(2030, 3, 10, 2, 30, 0, DateTimeKind.Unspecified),
            ClientTimeZoneId = "America/New_York"
        });

        var problemResult = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ValidationProblemDetails>(problemResult.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Equal(localizedMessage, problem.Detail);
        Assert.Equal(
            [localizedMessage],
            problem.Errors[nameof(PostEditRequest.ScheduledPublishLocalTime)]);
    }

    [Fact]
    public async Task CreateOrEdit_BodyOnlyDraftCanBeSavedButNotPublished()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, useExceptionHandler: true,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(PostController)]);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "collaborator");
        using var token = await client.GetAsync("/test/antiforgery", ct);
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));

        const string route = "/api/post/createoredit";
        var model = new PostEditRequest
        {
            PostStatus = PostStatus.Draft,
            EditorContent = "Unfinished text",
            ContentType = "markdown",
            LanguageCode = "en-US"
        };
        using var saved = await client.PostAsJsonAsync(route, model, ct);
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(ct));
        var response = await saved.Content.ReadFromJsonAsync<SavePostResponse>(ct);
        Assert.NotNull(response);
        model.PostId = response.PostId;
        model.LastModifiedUtc = response.LastModifiedUtc;
        model.Action = PostSaveAction.Publish;
        using var publish = await client.PostAsJsonAsync(route, model, ct);
        Assert.Equal(HttpStatusCode.BadRequest, publish.StatusCode);
        Assert.Equal("application/problem+json", publish.Content.Headers.ContentType?.MediaType);

        using var quickPublish = await client.PutAsync($"/api/post/{model.PostId}/publish", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, quickPublish.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var draft = await db.Post.SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, draft.PostStatus);
        Assert.Empty(draft.Title);
        Assert.Empty(draft.Slug);
        Assert.Empty(draft.ContentAbstract);
    }

    [Fact]
    public async Task CreateOrEdit_MissingPostReturnsConflict_UnexpectedWriteFailureReturnsServerError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, useExceptionHandler: true,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(PostController)]);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "collaborator");
        using var token = await client.GetAsync("/test/antiforgery", ct);
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));

        const string route = "/api/post/createoredit";
        var model = new PostEditRequest
        {
            PostId = Guid.NewGuid(),
            Title = "Example",
            Slug = "example",
            Abstract = "Summary",
            EditorContent = "Body",
            PostStatus = PostStatus.Draft,
            ContentType = "markdown",
            LanguageCode = "en-US"
        };
        using var missing = await client.PostAsJsonAsync(route, model, ct);
        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);

        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER reject_post BEFORE INSERT ON Post BEGIN SELECT RAISE(ABORT, 'synthetic insert failure'); END;", ct);
        model.PostId = Guid.Empty;
        using var failed = await client.PostAsJsonAsync(route, model, ct);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal("application/problem+json", failed.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("synthetic insert failure", await failed.Content.ReadAsStringAsync(ct));
        Assert.False(await db.Post.AnyAsync(ct));
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));
    }

    [Fact]
    public async Task CreateOrEdit_ValidLocalSchedule_DispatchesUtcFeatureValue()
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        SavePostCommand? dispatchedCommand = null;
        var commandMediator = new Mock<ICommandMediator>();
        commandMediator
            .Setup(mediator => mediator.SendAsync(
                It.IsAny<SavePostCommand>(),
                It.IsAny<CommandMediationSettings>(),
                request.Token))
            .Callback<ICommand<SavePostResponse>, CommandMediationSettings, CancellationToken>((command, _, _) =>
                dispatchedCommand = Assert.IsType<SavePostCommand>(command))
            .ReturnsAsync(new SavePostResponse(Guid.NewGuid(), null));
        var controller = new PostController(
            commandMediator.Object,
            Mock.Of<IQueryMediator>(),
            new BlogConfig(),
            Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("example.com");
        controller.HttpContext.TraceIdentifier = "b2-http-post-trace";
        controller.HttpContext.RequestAborted = request.Token;

        var result = await controller.CreateOrEdit(new PostEditRequest
        {
            PostStatus = PostStatus.Draft,
            Action = PostSaveAction.Schedule,
            ScheduledPublishLocalTime = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Unspecified),
            ClientTimeZoneId = "UTC"
        });

        Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(dispatchedCommand);
        Assert.Equal(
            new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            dispatchedCommand.Payload.ScheduledPublishTimeUtc);
        Assert.Equal(DateTimeKind.Utc, dispatchedCommand.Payload.ScheduledPublishTimeUtc!.Value.Kind);
        Assert.Equal("b2-http-post-trace", dispatchedCommand.Context.TraceIdentifier);
        var serializedContext = JsonSerializer.Serialize(dispatchedCommand.Context, JsonSerializerOptions.Web);
        Assert.DoesNotContain("traceIdentifier", serializedContext);
        Assert.DoesNotContain("b2-http-post-trace", serializedContext);
    }
    private static PostController CreateStateChangeController(ICommandMediator commandMediator)
    {
        var controller = new PostController(
            commandMediator,
            Mock.Of<IQueryMediator>(),
            new BlogConfig(),
            Mock.Of<IStringLocalizer<Program>>(), Mock.Of<ILogger<PostController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "admin")], "test"));
        controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");
        controller.Request.Headers.UserAgent = "post-controller-test";
        return controller;
    }

    private static Task<IActionResult> InvokeStateChangeAsync(PostController controller, string operation, Guid postId) => operation switch
    {
        "recycle" => controller.Delete(postId),
        "publish" => controller.Publish(postId),
        "unpublish" => controller.Unpublish(postId),
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };
}
