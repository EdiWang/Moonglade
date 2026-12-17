using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.ActivityLog;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Category;
using Moonglade.Features.Comment;
using Moonglade.Moderation;
using Moonglade.Web.Controllers;
using Moonglade.Web.Models;
using Moonglade.Web.Services;
using Moonglade.Web.Tests.TestSupport;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Moonglade.Web.Tests.Controllers;

public class CollaboratorAccessHttpTests
{
    private const string Id = "575f4f24-7f4b-44e4-b2b5-8f38abec0dc3";

    private static readonly (string Method, string Path)[] ContentRoutes =
    [
        ("GET", "/admin/post"), ("GET", "/admin/post/draft"), ("GET", "/admin/post/scheduled"),
        ("GET", "/admin/post/edit"), ("GET", $"/admin/post/edit/{Id}"), ("GET", $"/admin/post/preview/{Id}"),
        ("POST", "/admin/post/preview"), ("POST", "/admin/post/preview?handler=Live"),
        ("GET", "/admin/post/recycle-bin"), ("GET", "/admin/page"), ("GET", "/admin/page/edit"),
        ("GET", $"/admin/page/edit/{Id}"), ("GET", $"/admin/page/preview/{Id}"),
        ("GET", "/admin/page/recycle-bin"), ("GET", "/admin/category"), ("GET", "/admin/tags"),
        ("GET", "/admin/comments"), ("GET", "/admin/comments?status=unpublished"),
        ("GET", "/api/post/list"), ("GET", "/api/post/meta"), ("GET", "/api/post/drafts"), ("GET", $"/api/post/{Id}"),
        ("POST", $"/api/post/drafts/{Id}/preview"), ("POST", "/api/post/drafts/word-counts"),
        ("PUT", $"/api/post/drafts/{Id}/recycle"),
        ("GET", "/api/post/quick-open"), ("POST", $"/api/post/{Id}/preview"),
        ("GET", $"/api/post/{Id}/metadata"), ("PATCH", $"/api/post/{Id}/metadata"),
        ("POST", "/api/post/bulk"), ("POST", "/api/post/createoredit"), ("PUT", $"/api/post/{Id}/publish"), ("PUT", $"/api/post/{Id}/unpublish"),
        ("DELETE", $"/api/post/{Id}/recycle"), ("POST", "/api/post/keep-alive"), ("GET", "/api/post/list/recyclebin"),
        ("POST", $"/api/post/recyclebin/{Id}/preview"),
        ("PUT", $"/api/schedule/{Id}/schedule"), ("PUT", $"/api/schedule/{Id}/reschedule"),
        ("PUT", $"/api/schedule/{Id}/publish"), ("PUT", $"/api/schedule/{Id}/cancel"), ("PUT", $"/api/schedule/{Id}/recycle"),
        ("POST", "/api/post/recyclebin/restore"),
        ("POST", $"/api/post/{Id}/restore"), ("POST", $"/api/post/page/{Id}/restore"),
        ("GET", "/api/page/segment/list"), ("GET", $"/api/page/{Id}"), ("POST", "/api/page"),
        ("PATCH", $"/api/page/{Id}/properties"), ("POST", "/admin/page/preview?handler=Render"),
        ("PUT", $"/api/page/{Id}"), ("DELETE", $"/api/page/{Id}"),
        ("GET", "/api/category/list"), ("GET", "/api/category/100"), ("POST", "/api/category"),
        ("PUT", "/api/category/100"), ("DELETE", "/api/category/100"),
        ("GET", "/api/tags/names"), ("GET", "/api/tags/list"), ("GET", "/api/tags/list/count"),
        ("POST", "/api/tags"), ("PUT", "/api/tags/100"), ("DELETE", "/api/tags/100"),
        ("PATCH", "/api/tags/100"),
        ("GET", "/api/tags/100/posts"), ("DELETE", $"/api/tags/100/posts/{Id}"),
        ("GET", "/api/comment/list"), ("GET", "/api/comment/list?inbox=true"),
        ("GET", "/api/comment/list?articleLookup=true"), ("PUT", $"/api/comment/{Id}/approval/toggle"),
        ("PUT", $"/api/comment/{Id}/approval/toggle?isApproved=true"),
        ("POST", $"/api/comment/{Id}/reply"), ("DELETE", "/api/comment"), ("POST", "/image")
    ];

    private static readonly (string Method, string Path)[] OwnerRoutes =
    [
        ("GET", "/admin"), ("GET", "/admin/dashboard"), ("GET", "/admin/about"), ("GET", "/admin/account"),
        ("GET", "/admin/account/oidc"), ("GET", "/admin/account/oidc/verify"), ("POST", "/admin/account/oidc"),
        ("GET", "/admin/activitylogs"), ("GET", "/admin/mention"), ("GET", "/admin/menu"), ("GET", "/admin/widgets"),
        ("GET", "/admin/settings/general"), ("GET", "/admin/settings/advanced"), ("GET", "/admin/settings/appearance"),
        ("GET", "/admin/settings/comment"), ("GET", "/admin/settings/content"), ("GET", "/admin/settings/image"),
        ("GET", "/admin/settings/notification"), ("GET", "/admin/settings/seo"), ("GET", "/admin/settings/subscription"),
        ("GET", "/admin/settings/verification-files"),
        ("POST", "/api/settings/general"), ("POST", "/api/settings/content"), ("POST", "/api/settings/comment"),
        ("POST", "/api/settings/notification"), ("POST", "/api/settings/email/test"), ("POST", "/api/settings/seo"),
        ("POST", "/api/settings/subscription"), ("POST", "/api/settings/watermark"), ("POST", "/api/settings/advanced"),
        ("POST", "/api/settings/appearance"), ("PATCH", "/api/settings/general"),
        ("GET", "/api/settings/custom-menu"), ("POST", "/api/settings/custom-menu"),
        ("GET", "/api/widgets"), ("POST", "/api/widgets/preview"), ("PUT", "/api/widgets"),
        ("POST", "/api/theme"), ("DELETE", "/api/theme/100"),
        ("GET", "/api/mention/list"), ("DELETE", "/api/mention"), ("DELETE", "/api/mention/clear"),
        ("GET", "/api/activitylog/eventtypes"), ("GET", "/api/activitylog/list"), ("GET", "/api/activitylog/export"),
        ("GET", "/api/activitylog/1/metadata"), ("DELETE", "/api/activitylog/clear"),
        ("GET", "/api/dataporting/export/posts"), ("GET", "/api/dataporting/export/pages"),
        ("GET", "/api/site-verification-files/list"), ("GET", $"/api/site-verification-files/{Id}"),
        ("POST", "/api/site-verification-files"), ("PUT", $"/api/site-verification-files/{Id}"),
        ("POST", $"/api/site-verification-files/{Id}/toggle"), ("DELETE", $"/api/site-verification-files/{Id}"),
        ("GET", "/siteicon"), ("POST", "/siteicon"), ("PUT", "/api/account/profile"), ("GET", "/api/account/email"),
        ("PUT", "/api/account/email"), ("PUT", "/api/account/password/local"),
        ("PUT", "/api/account/totp/local/reset"), ("POST", "/avatar"), ("POST", "/api/account/avatar"),
        ("PUT", "/api/account/avatar/gravatar"), ("GET", "/auth/me"),
        ("POST", "/api/post/recyclebin/destroy"),
        ("DELETE", $"/api/post/{Id}/destroy"), ("DELETE", $"/api/post/page/{Id}/destroy"),
        ("DELETE", "/api/post/recyclebin"), ("DELETE", "/api/post/page/recyclebin")
    ];

    private static readonly (string Method, string Path)[] PublicRoutes =
    [
        ("GET", "/"), ("GET", "/post/2026/11/26/sample"), ("GET", "/page/sample"),
        ("GET", "/rss"), ("GET", "/atom"), ("GET", "/opml"), ("GET", "/auth/signin"),
        ("GET", "/avatar"), ("GET", "/favicon.ico"), ("GET", "/image/sample.svg"),
        ("HEAD", "/image/sample.svg"), ("POST", $"/api/comment/{Id}"), ("POST", "/webmention"),
        ("POST", "/api/postview"), ("POST", "/api/language/set")
    ];

    [Theory]
    [InlineData("admin")]
    [InlineData("collaborator")]
    public async Task LegacyScheduled_RedirectsToFilteredDrafts(string user)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(ct: ct, enableAntiforgeryEndpoint: true);
        using var client = await CreateClientAsync(fixture, user, ct);
        using var response = await client.GetAsync("/admin/post/scheduled", ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/post/draft?filter=scheduled", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("markdown", "A **draft**", "<strong>draft</strong>")]
    [InlineData("html", "<p>Changes</p>", "<p>Changes</p>")]
    public async Task LivePreview_OnlyRendersCurrentBody(string format, string source, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, includeSettings: true,
            enableAntiforgeryEndpoint: true);
        using var client = await CreateClientAsync(fixture, "collaborator", ct);
        const string path = "/admin/post/preview?handler=Live";
        using var content = new FormUrlEncodedContent([new("contentType", format), new("editorContent", source)]);
        using var rendered = await client.PostAsync(path, content, ct);
        Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
        Assert.True(rendered.Headers.CacheControl?.NoStore);
        Assert.Equal("application/json", rendered.Content.Headers.ContentType?.MediaType);
        Assert.Contains(expected, await rendered.Content.ReadFromJsonAsync<string>(ct));

        using var invalid = await client.PostAsync(path, new FormUrlEncodedContent([new("contentType", "invalid")]), ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        client.DefaultRequestHeaders.Remove("XSRF-TOKEN");
        using var rejected = await client.PostAsync(path, content, ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Post.AnyAsync(ct));
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));
    }

    [Fact]
    public async Task EditorPreview_RequiresAntiforgeryAndRendersWithoutCreatingAPost()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, includeSettings: true,
            enableAntiforgeryEndpoint: true);
        using var client = await CreateClientAsync(fixture, "collaborator", ct);
        const string path = "/admin/post/preview";
        using var invalid = await client.PostAsync(path, new FormUrlEncodedContent(
            [new("contentType", "invalid")]), ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var content = new MultipartFormDataContent
        {
            { new StringContent("markdown"), "contentType" },
            { new StringContent("Unpublished **notes**"), "editorContent" }
        };
        using var preview = await client.PostAsync(path, content, ct);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True(preview.Headers.CacheControl?.NoStore);
        Assert.Contains("frame-ancestors 'none'", preview.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", preview.Headers.GetValues("Referrer-Policy").Single());

        using var shared = await client.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.NotFound, shared.StatusCode);
        client.DefaultRequestHeaders.Remove("XSRF-TOKEN");
        using var rejected = await client.PostAsync(path, content, ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Post.AnyAsync(ct));
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));
    }

    [Fact]
    public async Task DirectRoutes_EnforceContentAndOwnerPermissionsWithValidAntiforgery()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(ct: ct, includeSettings: true,
            configureServices: services => services.Configure<MvcOptions>(options => options.Filters.Add(new RouteProbeFilter())),
            enableAntiforgeryEndpoint: true, additionalControllers:
            [
                typeof(AccountController), typeof(AssetsController), typeof(AuthController), typeof(CategoryController),
                typeof(CommentController), typeof(DataPortingController), typeof(ImageController), typeof(LanguageController),
                typeof(MentionController), typeof(OwnerAvatarController), typeof(PageController), typeof(PostController),
                typeof(PostViewController), typeof(RecycleBinController), typeof(ScheduleController),
                typeof(SiteVerificationFilesController), typeof(SubscriptionController), typeof(TagsController),
                typeof(ThemeController), typeof(WidgetsController)
            ]);

        foreach (var user in new[] { "admin", "collaborator", "reader", null })
        {
            using var client = await CreateClientAsync(fixture, user, ct);
            var denied = user is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            await AssertRoutes(client, user, ContentRoutes,
                user is "admin" or "collaborator" ? HttpStatusCode.NoContent : denied, ct);
            await AssertRoutes(client, user, OwnerRoutes, user == "admin" ? HttpStatusCode.NoContent : denied, ct);
            await AssertRoutes(client, user, PublicRoutes, HttpStatusCode.NoContent, ct);
        }
    }

    [Fact]
    public async Task CollaboratorWrites_KeepPublicAuthorAndPersistActorSnapshotForOwnerHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(ct: ct,
            configureServices: AddCommentServices,
            enableAntiforgeryEndpoint: true,
            additionalControllers: [typeof(PostController), typeof(CategoryController), typeof(CommentController), typeof(RecycleBinController)]);
        using var collaborator = await CreateClientAsync(fixture, "collaborator", ct);
        using var owner = await CreateClientAsync(fixture, "admin", ct);
        var post = new PostEditRequest
        {
            Title = "Shared draft",
            Slug = "shared-draft",
            Author = "Public byline",
            EditorContent = "Body",
            Abstract = "Summary",
            PostStatus = PostStatus.Draft,
            ContentType = "markdown",
            LanguageCode = "en-US",
            SelectedCatIds = [],
            EnableComment = true
        };
        using var saved = await owner.PostAsJsonAsync("/api/post/createoredit", post, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var createdPost = (await saved.Content.ReadFromJsonAsync<SavePostResponse>(ct))!;
        Assert.NotEqual(default, createdPost.CreateTimeUtc);
        Assert.Equal(createdPost.CreateTimeUtc, createdPost.LastModifiedUtc);
        Assert.Null(createdPost.PublishDate);
        var postId = createdPost.PostId;
        post.PostId = postId;
        post.LastModifiedUtc = createdPost.LastModifiedUtc;
        post.ContentType = "html";
        using var conflicting = await collaborator.PostAsJsonAsync("/api/post/createoredit", post, ct);
        Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
        post.ContentType = "markdown";
        post.Title = "Updated shared draft";
        using var updated = await collaborator.PostAsJsonAsync("/api/post/createoredit", post, ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var savedPost = (await updated.Content.ReadFromJsonAsync<SavePostResponse>(ct))!;
        post.Title = "Stale owner edit";
        using var stale = await owner.PostAsJsonAsync("/api/post/createoredit", post, ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        post.Title = "Updated shared draft";
        var details = (await collaborator.GetFromJsonAsync<Moonglade.Data.DTO.PostEditDetail>($"/api/post/{postId}", ct))!;
        Assert.Equal(createdPost.CreateTimeUtc, savedPost.CreateTimeUtc);
        Assert.Equal(savedPost.CreateTimeUtc, details.CreateTimeUtc);
        Assert.Equal(savedPost.LastModifiedUtc, details.LastModifiedUtc);
        using var deniedDestroy = await collaborator.DeleteAsync($"/api/post/{postId}/destroy", ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedDestroy.StatusCode);
        var category = new CreateCategoryCommand { DisplayName = "Shared category", Slug = "shared", Note = "Description" };
        using var created = await collaborator.PostAsJsonAsync("/api/category", category, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using (var scope = fixture.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            var storedPost = await db.Post.SingleAsync(row => row.Id == postId, ct);
            Assert.Equal(post.Title, storedPost.Title);
            Assert.Equal("Public byline", storedPost.Author);
            db.Comment.Add(new CommentEntity
            {
                Id = Guid.NewGuid(),
                PostId = postId,
                Username = "Visitor",
                Email = "visitor@example.test",
                IPAddress = "192.0.2.13",
                CommentContent = "Comment text",
                CreateTimeUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        using var comments = JsonDocument.Parse(await collaborator.GetStringAsync("/api/comment/list", ct));
        var comment = Assert.Single(comments.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("visitor@example.test", comment.GetProperty("email").GetString());
        Assert.Equal("192.0.2.13", comment.GetProperty("ipAddress").GetString());
        Assert.False(comment.TryGetProperty("postId", out _));
        Assert.False(comments.RootElement.TryGetProperty("statusCounts", out _));

        using var inbox = JsonDocument.Parse(await collaborator.GetStringAsync(
            $"/api/comment/list?search=VISITOR&postId={postId}&isApproved=false", ct));
        var inboxResult = inbox.RootElement;
        var inboxComment = Assert.Single(inboxResult.GetProperty("items").EnumerateArray());
        Assert.Equal(postId, inboxComment.GetProperty("postId").GetGuid());
        Assert.False(inboxComment.TryGetProperty("postUrl", out _));
        Assert.Equal(1, inboxResult.GetProperty("totalItemCount").GetInt32());
        var statusCounts = inboxResult.GetProperty("statusCounts");
        Assert.Equal(1, statusCounts.GetProperty("all").GetInt32());
        Assert.Equal(1, statusCounts.GetProperty("unpublished").GetInt32());
        Assert.Equal(0, statusCounts.GetProperty("approved").GetInt32());

        using var articles = JsonDocument.Parse(await collaborator.GetStringAsync(
            "/api/comment/list?articleLookup=true&articleSearch=SHARED-DRAFT", ct));
        var article = Assert.Single(articles.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(postId, article.GetProperty("id").GetGuid());
        Assert.Equal("shared-draft", article.GetProperty("slug").GetString());
        Assert.False(article.GetProperty("isPublic").GetBoolean());

        using var invalidPage = await collaborator.GetAsync("/api/comment/list?inbox=true&pageIndex=0", ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);

        var rows = await fixture.Store.ReadLogsAsync(ct);
        Assert.Equal(2, rows.Count(row => row.ActorKind == ActivityActorKind.Collaborator));
        var ownerRow = Assert.Single(rows, row => row.EventKey == ActivityEvents.PostCreated && row.ActorAccountId == ActivityLogHttpFixture.OwnerId);
        Assert.Equal(ActivityActorKind.Administrator, ownerRow.ActorKind);
        foreach (var eventKey in new[] { ActivityEvents.PostUpdated, ActivityEvents.CategoryCreated })
        {
            var row = Assert.Single(rows, row => row.ActorKind == ActivityActorKind.Collaborator && row.EventKey == eventKey);
            Assert.Equal(ActivityLogHttpFixture.CollaboratorId, row.ActorAccountId);
            Assert.Equal("Collaborator display name", row.ActorDisplayName);
            using var detail = JsonDocument.Parse(await owner.GetStringAsync($"/api/activitylog/{row.Id}/metadata", ct));
            Assert.Equal(ActivityLogHttpFixture.CollaboratorId, detail.RootElement.GetProperty("actorAccountId").GetGuid());
            Assert.Equal("Collaborator", detail.RootElement.GetProperty("actorKind").GetString());
        }

        var legacy = rows.First(row => row.ActorDisplayName == "historical-admin");
        using var legacyDetail = JsonDocument.Parse(await owner.GetStringAsync($"/api/activitylog/{legacy.Id}/metadata", ct));
        Assert.False(legacyDetail.RootElement.TryGetProperty("actorAccountId", out _));
        using var denied = await collaborator.DeleteAsync("/api/activitylog/clear", ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(rows.Select(row => row.Id), (await fixture.Store.ReadLogsAsync(ct)).Select(row => row.Id));
    }

    [Fact]
    public async Task CommentApproval_RequiresAntiforgeryAndAuditsOnlyExplicitTransitionsWhileKeepingLegacyToggle()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            configureServices: AddCommentServices,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(CommentController)]);
        var commentId = Guid.NewGuid();
        var postId = Guid.NewGuid();
        using (var scope = fixture.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            db.Post.Add(new PostEntity { Id = postId, Title = "Fixture", CreateTimeUtc = DateTime.UtcNow });
            db.Comment.Add(new CommentEntity { Id = commentId, PostId = postId, CommentContent = "Feedback", CreateTimeUtc = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        var route = $"/api/comment/{commentId}/approval/toggle";
        using var withoutToken = fixture.App.GetTestClient();
        withoutToken.DefaultRequestHeaders.Add("X-B1-User", "collaborator");
        using var denied = await withoutToken.PutAsync($"{route}?isApproved=true", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        using var collaborator = await CreateClientAsync(fixture, "collaborator", ct);
        using var invalid = await collaborator.PutAsync($"{route}?isApproved=unknown", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var missing = await collaborator.PutAsync($"/api/comment/{Guid.NewGuid()}/approval/toggle?isApproved=true", null, ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var approved = await collaborator.PutAsync($"{route}?isApproved=true", null, ct);
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Assert.Equal(commentId, await approved.Content.ReadFromJsonAsync<Guid>(ct));
        }

        var explicitAudit = Assert.Single(await fixture.Store.ReadLogsAsync(ct));
        Assert.Equal(ActivityEvents.CommentApprovalToggled, explicitAudit.EventKey);
        Assert.Equal(commentId.ToString(), explicitAudit.TargetId);
        Assert.Equal(ActivityLogHttpFixture.CollaboratorId, explicitAudit.ActorAccountId);

        using var legacy = await collaborator.PutAsync(route, null, ct);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        Assert.Equal(commentId, await legacy.Content.ReadFromJsonAsync<Guid>(ct));
        using var comments = JsonDocument.Parse(await collaborator.GetStringAsync("/api/comment/list?isApproved=false", ct));
        Assert.Equal(commentId, Assert.Single(comments.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(2, (await fixture.Store.ReadLogsAsync(ct)).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Anonymous_InvalidComment_ReturnsValidationProblem(bool missingBody)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            configureServices: AddCommentServices,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(CommentController)]);
        using var client = await CreateClientAsync(fixture, null, ct);
        var payload = missingBody ? null : new CommentRequest { Username = "Reader", Content = "Hello" };
        using var response = await client.PostAsJsonAsync($"/api/comment/{Id}", payload, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(ct);
        Assert.NotEmpty(problem!.Errors[missingBody ? string.Empty : "postId"]);
    }

    [Fact]
    public async Task Collaborator_BlankReply_ReturnsValidationProblem()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            configureServices: AddCommentServices,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(CommentController)]);
        using var client = await CreateClientAsync(fixture, "collaborator", ct);
        using var response = await client.PostAsJsonAsync($"/api/comment/{Id}/reply", " ", ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(ct);
        Assert.NotEmpty(problem!.Errors[string.Empty]);
    }

    [Theory]
    [InlineData("/post", "/post")]
    [InlineData("https://example.test/", "/")]
    public async Task Anonymous_SetLanguage_SetsCultureCookieAndRedirectsLocally(string returnUrl, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(LanguageController)]);
        using var client = await CreateClientAsync(fixture, null, ct);
        using var form = new FormUrlEncodedContent([new("culture", " en-GB "), new("returnUrl", returnUrl)]);
        using var response = await client.PostAsync("/api/language/set", form, ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location?.OriginalString);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains(".AspNetCore.Culture=c=en-GB|uic=en-GB", Uri.UnescapeDataString(cookie));
    }

    [Theory]
    [InlineData(" ", "Culture parameter is required")]
    [InlineData("!", "Invalid culture format")]
    public async Task Anonymous_InvalidCulture_ReturnsBadRequestWithoutCookie(string culture, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct,
            enableAntiforgeryEndpoint: true, additionalControllers: [typeof(LanguageController)]);
        using var client = await CreateClientAsync(fixture, null, ct);
        using var form = new FormUrlEncodedContent([new("culture", culture), new("returnUrl", "/")]);
        using var response = await client.PostAsync("/api/language/set", form, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadAsStringAsync(ct));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private static void AddCommentServices(IServiceCollection services)
    {
        services.AddContentModerator();
        services.AddSingleton<CommentSubmissionGuard>();
    }

    private static async Task<HttpClient> CreateClientAsync(ActivityLogHttpFixture fixture, string? user, CancellationToken ct)
    {
        var client = fixture.App.GetTestClient();
        if (user is not null) client.DefaultRequestHeaders.Add("X-B1-User", user);
        using var token = await client.GetAsync("/test/antiforgery", ct);
        token.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", token.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("XSRF-TOKEN", await token.Content.ReadAsStringAsync(ct));
        return client;
    }

    private static async Task AssertRoutes(HttpClient client, string? user,
        IEnumerable<(string Method, string Path)> routes, HttpStatusCode status, CancellationToken ct)
    {
        foreach (var (method, path) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await client.SendAsync(request, ct);
            Assert.True(response.StatusCode == status,
                $"{user ?? "anonymous"} {method} {path}: expected {status}, received {response.StatusCode}.");
        }
    }

    // Stop after routing, permission checks and antiforgery so the matrix can cover write routes without performing those writes.
    private sealed class RouteProbeFilter : IResourceFilter
    {
        public void OnResourceExecuting(ResourceExecutingContext context) => context.Result = new NoContentResult();

        public void OnResourceExecuted(ResourceExecutedContext context) { }
    }
}
