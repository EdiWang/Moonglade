using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moonglade.Web.Controllers;
using Moonglade.Web.Models;
using Moonglade.Web.Tests.TestSupport;
using Moq;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Moonglade.Web.Tests.Controllers;

public partial class ActivityLogHttpTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DraftRecycle_RequiresVersionAndAuditsMatchingDraft(bool nullVersion)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, additionalControllers: [typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Draft", "draft", DateTime.UtcNow);
        post.ScheduledPublishTimeUtc = null;
        if (nullVersion) post.LastModifiedUtc = null;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        var route = $"/api/post/drafts/{post.Id}/recycle";
        var body = new Dictionary<string, DateTimeOffset?>();
        using var missing = await client.PutAsJsonAsync(route, body, ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.False((await db.Post.AsNoTracking().SingleAsync(ct)).IsDeleted);
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));

        body["expectedModifiedUtc"] = post.LastModifiedUtc is { } modified
            ? new DateTimeOffset(modified).ToOffset(TimeSpan.FromHours(8)) : null;
        using var response = await client.PutAsJsonAsync(route, body, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.True(saved.IsDeleted);
        Assert.NotNull(saved.DeletedAtUtc);
        Assert.Equal(ActivityLogHttpFixture.OwnerId, saved.DeletedByAccountId);
        var audit = Assert.Single(await fixture.Store.ReadLogsAsync(ct));
        Assert.Equal(ActivityEvents.PostDeleted, audit.EventKey);
        Assert.Equal(post.Id.ToString(), audit.TargetId);
        Assert.Equal(ActivityLogHttpFixture.OwnerId, audit.ActorAccountId);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("expectedNull")]
    [InlineData("storedNull")]
    [InlineData("published")]
    [InlineData("scheduled")]
    [InlineData("deleted")]
    [InlineData("missing")]
    public async Task DraftRecycle_RejectsChangedOrMissingDraftWithoutAudit(string scenario)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, additionalControllers: [typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Draft", "draft", DateTime.UtcNow);
        if (scenario != "scheduled") post.ScheduledPublishTimeUtc = null;
        if (scenario == "published") post.PostStatus = PostStatus.Published;
        if (scenario == "deleted")
        {
            post.IsDeleted = true;
            post.DeletedAtUtc = post.LastModifiedUtc;
            post.DeletedByAccountId = ActivityLogHttpFixture.CollaboratorId;
        }
        var expected = scenario switch
        {
            "stale" => post.LastModifiedUtc?.AddTicks(-1),
            "expectedNull" => null,
            _ => post.LastModifiedUtc
        };
        if (scenario == "storedNull") post.LastModifiedUtc = null;
        if (scenario != "missing") db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        using var response = await client.PutAsJsonAsync($"/api/post/drafts/{post.Id}/recycle", new RecycleDraftRequest(expected), ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));
        if (scenario == "missing")
        {
            Assert.False(await db.Post.AnyAsync(ct));
            return;
        }
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(post.IsDeleted, saved.IsDeleted);
        Assert.Equal(post.DeletedAtUtc, saved.DeletedAtUtc);
        Assert.Equal(post.DeletedByAccountId, saved.DeletedByAccountId);
        Assert.Equal(post.LastModifiedUtc, saved.LastModifiedUtc);
        Assert.Equal(post.ScheduledPublishTimeUtc, saved.ScheduledPublishTimeUtc);
        Assert.Equal(post.PostStatus, saved.PostStatus);
    }

    [Fact]
    public async Task Schedule_EventFailureStillWakesAndAudits()
    {
        var ct = TestContext.Current.CancellationToken;
        var events = new Mock<IEventMediator>();
        events.Setup(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), It.IsAny<EventMediationSettings>(), CancellationToken.None))
            .ThrowsAsync(new InvalidOperationException("Cache invalidation failed"));
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            configureServices: services => services.AddSingleton(events.Object), additionalControllers: [typeof(ScheduleController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Draft", "draft", DateTime.UtcNow);
        post.ScheduledPublishTimeUtc = null;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var wake = scope.ServiceProvider.GetRequiredService<ScheduledPublishWakeUp>().GetWakeToken();
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        var target = DateTime.UtcNow.Date.AddDays(2);
        using var response = await client.PutAsJsonAsync($"/api/schedule/{post.Id}/schedule",
            new ScheduleChangeRequest(null, post.LastModifiedUtc, DateTime.SpecifyKind(target, DateTimeKind.Unspecified), "UTC"), ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        events.Verify(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), It.IsAny<EventMediationSettings>(), CancellationToken.None), Times.Once);
        Assert.Equal(target, (await db.Post.AsNoTracking().SingleAsync(ct)).ScheduledPublishTimeUtc);
        Assert.True(wake.IsCancellationRequested);
        var audit = Assert.Single(await fixture.Store.ReadLogsAsync(ct));
        Assert.Equal(ActivityEvents.PostUpdated, audit.EventKey);
        Assert.Equal(post.Id.ToString(), audit.TargetId);
    }

    [Fact]
    public async Task BulkRecycleBin_RestoresUnscheduledDraftAndLogsOnlyChangedPosts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(PostController), typeof(RecycleBinController), typeof(ScheduleController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Scheduled", "scheduled", DateTime.UtcNow.AddDays(1));
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        using var recycle = await client.PutAsJsonAsync($"/api/schedule/{post.Id}/recycle",
            new ScheduleChangeRequest(post.ScheduledPublishTimeUtc, post.LastModifiedUtc), ct);
        recycle.EnsureSuccessStatusCode();
        var deleted = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.True(deleted.IsDeleted);
        Assert.Null(deleted.ScheduledPublishTimeUtc);
        Assert.NotNull(deleted.DeletedAtUtc);
        var item = new RecycledPostItem(post.Id, deleted.DeletedAtUtc);
        const string restore = "/api/post/recyclebin/restore";
        using var invalid = await client.PostAsJsonAsync(restore, new[] { item, item }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var response = await client.PostAsJsonAsync(restore, new[] { item, new RecycledPostItem(Guid.NewGuid(), null) }, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<BulkRecycleBinResult>(ct);
        Assert.Equal(post.Id, Assert.Single(result!.ChangedIds));
        Assert.Equal(1, result.Skipped);
        var restored = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.False(restored.IsDeleted);
        Assert.Equal(PostStatus.Draft, restored.PostStatus);
        Assert.Null(restored.ScheduledPublishTimeUtc);
        using var again = await client.DeleteAsync($"/api/post/{post.Id}/recycle", ct);
        again.EnsureSuccessStatusCode();
        using var stale = await client.PostAsJsonAsync(restore, new[] { item }, ct);
        Assert.Equal(1, (await stale.Content.ReadFromJsonAsync<BulkRecycleBinResult>(ct))!.Skipped);
        var next = (await db.Post.AsNoTracking().SingleAsync(ct)).DeletedAtUtc;
        using var destroy = await client.PostAsJsonAsync("/api/post/recyclebin/destroy",
            new[] { item with { DeletedAtUtc = next } }, ct);
        destroy.EnsureSuccessStatusCode();
        Assert.False(await db.Post.AnyAsync(ct));
        Assert.Equal(1, await db.ActivityLog.CountAsync(e => e.EventKey == ActivityEvents.PostRestored, ct));
        Assert.Equal(1, await db.ActivityLog.CountAsync(e => e.EventKey == ActivityEvents.PostPermanentlyDeleted, ct));
    }

    [Fact]
    public async Task Schedule_RequiresCurrentDraftAndWakesOnlyAfterSaving()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(ScheduleController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Plain draft", "plain-draft", DateTime.UtcNow.AddDays(-1));
        post.ScheduledPublishTimeUtc = null;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var scheduler = scope.ServiceProvider.GetRequiredService<ScheduledPublishWakeUp>();
        var wake = scheduler.GetWakeToken();
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        var route = $"/api/schedule/{post.Id}/schedule";
        var target = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(4).AddHours(10), DateTimeKind.Unspecified);
        var request = new ScheduleChangeRequest(null, post.LastModifiedUtc, target, "Asia/Taipei");
        foreach (var field in new[] { "expectedScheduleUtc", "expectedModifiedUtc" })
        {
            var body = JsonSerializer.SerializeToNode(request, JsonSerializerOptions.Web)!.AsObject();
            Assert.True(body.Remove(field));
            using var missing = await client.PutAsJsonAsync(route, body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        }
        foreach (var invalid in new[]
        {
            request with { ScheduledPublishLocalTime = null },
            request with { ScheduledPublishLocalTime = target.AddDays(-10) },
            request with { ClientTimeZoneId = "Invalid/Zone" }
        })
        {
            using var rejected = await client.PutAsJsonAsync(route, invalid, ct);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        foreach (var stale in new[]
        {
            request with { ExpectedScheduleUtc = post.LastModifiedUtc },
            request with { ExpectedModifiedUtc = null },
            request with { ExpectedModifiedUtc = post.LastModifiedUtc?.AddMinutes(-1) }
        })
        {
            using var conflict = await client.PutAsJsonAsync(route, stale, ct);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        }
        Assert.False(wake.IsCancellationRequested);
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));

        using var response = await client.PutAsJsonAsync(route, request, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(wake.IsCancellationRequested);
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(DateTime.SpecifyKind(target.AddHours(-8), DateTimeKind.Utc), saved.ScheduledPublishTimeUtc);
        Assert.True(saved.LastModifiedUtc > post.LastModifiedUtc);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Equal(post.PostContent, saved.PostContent);

        var nextWake = scheduler.GetWakeToken();
        using var replay = await client.PutAsJsonAsync(route, request, ct);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.False(nextWake.IsCancellationRequested);
        Assert.Equal("post.updated", Assert.Single(await fixture.Store.ReadLogsAsync(ct)).EventKey);
    }

    [Theory]
    [InlineData("cancel", HttpStatusCode.OK)]
    [InlineData("publish", HttpStatusCode.NotFound)]
    [InlineData("recycle", HttpStatusCode.NotFound)]
    public async Task DraftPreview_FollowsScheduleChanges(string operation, HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(ScheduleController), typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Scheduled", "scheduled", DateTime.UtcNow.AddDays(1));
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);

        async Task AssertPreviewAsync(HttpStatusCode status)
        {
            using var preview = await client.PostAsync($"/api/post/drafts/{post.Id}/preview", null, ct);
            Assert.Equal(status, preview.StatusCode);
            if (status != HttpStatusCode.OK) return;
            Assert.True(preview.Headers.CacheControl?.NoStore);
            Assert.Contains(post.PostContent, await preview.Content.ReadAsStringAsync(ct));
        }

        await AssertPreviewAsync(HttpStatusCode.OK);
        using var change = await client.PutAsJsonAsync($"/api/schedule/{post.Id}/{operation}",
            new ScheduleChangeRequest(post.ScheduledPublishTimeUtc, post.LastModifiedUtc), ct);
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Null(saved.ScheduledPublishTimeUtc);
        Assert.Equal(operation == "publish" ? PostStatus.Published : PostStatus.Draft, saved.PostStatus);
        Assert.Equal(operation == "recycle", saved.IsDeleted);
        await AssertPreviewAsync(expected);
    }

    [Fact]
    public async Task Reschedule_ValidatesWallTimeUpdatesVersionAndProtectsAgainstStaleClients()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(ScheduleController), typeof(PostController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Scheduled", "scheduled", DateTime.UtcNow.AddDays(-1));
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        var wake = scope.ServiceProvider.GetRequiredService<ScheduledPublishWakeUp>().GetWakeToken();
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        var route = $"/api/schedule/{post.Id}/reschedule";
        var target = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(4).AddHours(10), DateTimeKind.Unspecified);
        var request = new ScheduleChangeRequest(post.ScheduledPublishTimeUtc, post.LastModifiedUtc, target, "Asia/Taipei");
        using var preview = await client.PostAsync($"/api/post/drafts/{post.Id}/preview", null, ct);
        preview.EnsureSuccessStatusCode();
        Assert.True(preview.Headers.CacheControl?.NoStore);
        Assert.Contains(post.PostContent, await preview.Content.ReadAsStringAsync(ct));

        foreach (var invalid in new[]
        {
            request with { ScheduledPublishLocalTime = target.AddDays(-10) },
            request with { ClientTimeZoneId = "Invalid/Zone" },
            request with { ScheduledPublishLocalTime = new DateTime(2026, 3, 8, 2, 30, 0), ClientTimeZoneId = "America/New_York" },
            request with { ScheduledPublishLocalTime = new DateTime(2026, 11, 1, 1, 30, 0), ClientTimeZoneId = "America/New_York" }
        })
        {
            using var rejected = await client.PutAsJsonAsync(route, invalid, ct);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        Assert.False(wake.IsCancellationRequested);
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));

        using var response = await client.PutAsJsonAsync(route, request, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(wake.IsCancellationRequested);
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Equal(DateTime.SpecifyKind(target.AddHours(-8), DateTimeKind.Utc), saved.ScheduledPublishTimeUtc);
        Assert.NotEqual(post.LastModifiedUtc, saved.LastModifiedUtc);
        Assert.Equal(post.PostContent, saved.PostContent);

        var drafts = await client.GetFromJsonAsync<JsonElement>("/api/post/drafts", ct);
        var listed = Assert.Single(drafts.GetProperty("posts").EnumerateArray());
        Assert.Equal(post.Id, listed.GetProperty("id").GetGuid());
        Assert.Equal(saved.ScheduledPublishTimeUtc, listed.GetProperty("scheduledPublishTimeUtc").GetDateTime());

        foreach (var operation in new[] { "reschedule", "publish", "cancel", "recycle" })
        {
            using var stale = await client.PutAsJsonAsync($"/api/schedule/{post.Id}/{operation}", request, ct);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }
        var edit = new PostEditRequest
        {
            PostId = post.Id,
            Title = post.Title,
            Slug = post.Slug,
            Abstract = post.ContentAbstract,
            EditorContent = "Stale",
            ContentType = post.ContentType,
            LanguageCode = "en-us",
            PostStatus = PostStatus.Draft,
            Action = PostSaveAction.Schedule,
            LastModifiedUtc = post.LastModifiedUtc,
            ScheduledPublishLocalTime = target.AddDays(1),
            ClientTimeZoneId = "UTC"
        };
        using var editor = await client.PostAsJsonAsync("/api/post/createoredit", edit, ct);
        Assert.Equal(HttpStatusCode.Conflict, editor.StatusCode);
        Assert.Equal(saved.ScheduledPublishTimeUtc, (await db.Post.AsNoTracking().SingleAsync(ct)).ScheduledPublishTimeUtc);
        Assert.Equal("post.updated", Assert.Single(await fixture.Store.ReadLogsAsync(ct)).EventKey);
    }

    [Fact]
    public async Task CreateOrEdit_PastSchedule_ReturnsBadRequestWithoutPublishing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct, additionalControllers: [typeof(PostController)]);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var request = new PostEditRequest
        {
            Title = "Past schedule",
            Slug = "past-schedule",
            Abstract = "Abstract",
            EditorContent = "Content",
            ContentType = "html",
            LanguageCode = "en-us",
            PostStatus = PostStatus.Draft,
            Action = PostSaveAction.Schedule,
            ScheduledPublishLocalTime = new DateTime(2020, 1, 2, 12, 0, 0),
            ClientTimeZoneId = "UTC"
        };
        using var response = await client.PostAsJsonAsync("/api/post/createoredit", request, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        Assert.False(problem.RootElement.TryGetProperty("errors", out _));
        Assert.False(await db.Post.AnyAsync(ct));
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));
    }

    [Fact]
    public async Task RecycleBin_TracksActorGuardsPreviewAndChecksVersionBeforeRestoring()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(PostController), typeof(RecycleBinController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Recycled", "recycled", DateTime.UtcNow.AddDays(-1));
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        var url = $"/api/post/{post.Id}";
        var preview = $"/api/post/recyclebin/{post.Id}/preview";
        using var hidden = await client.PostAsync(preview, null, ct);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var recycle = await client.DeleteAsync(url + "/recycle", ct);
        recycle.EnsureSuccessStatusCode();
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(ActivityLogHttpFixture.OwnerId, saved.DeletedByAccountId);
        Assert.NotNull(saved.DeletedAtUtc);
        using var visible = await client.PostAsync(preview, null, ct);
        visible.EnsureSuccessStatusCode();
        Assert.True(visible.Headers.CacheControl?.NoStore);
        Assert.Null(saved.ScheduledPublishTimeUtc);
        using var stale = await client.PostAsJsonAsync(url + "/restore", new RestorePostRequest(null), ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var invalid = await client.PostAsJsonAsync(url + "/restore", new Dictionary<string, string>(), ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var missing = await client.PostAsJsonAsync<RestorePostRequest?>(url + "/restore", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var valid = await client.PostAsJsonAsync(url + "/restore",
            new RestorePostRequest(saved.DeletedAtUtc), ct);
        Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
        saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Null(saved.DeletedAtUtc);
        Assert.Null(saved.DeletedByAccountId);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Null(saved.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task RecycleBin_RejectsStaleClearAndProtectsRestoredPosts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            additionalControllers: [typeof(RecycleBinController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var first = B4HttpPost("First", "first", DateTime.UtcNow.AddDays(1));
        first.IsDeleted = true;
        first.Tags.Add(new TagEntity { DisplayName = "Cloud", NormalizedName = "CLOUD" });
        db.Post.Add(first);
        await db.SaveChangesAsync(ct);

        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        using var list = await client.GetAsync("/api/post/list/recyclebin", ct);
        list.EnsureSuccessStatusCode();
        var version = list.Headers.GetValues("X-Recycle-Bin-Version").Single();
        using var data = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
        Assert.Equal("Cloud", data.RootElement.GetProperty("posts")[0].GetProperty("tags")[0].GetString());

        var second = B4HttpPost("Second", "second", DateTime.UtcNow.AddDays(2));
        second.IsDeleted = true;
        db.Post.Add(second);
        await db.SaveChangesAsync(ct);
        using var stale = await client.DeleteAsync("/api/post/recyclebin?version=" + version, ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(2, await db.Post.CountAsync(p => p.IsDeleted, ct));
        Assert.Empty(await fixture.Store.ReadLogsAsync(ct));

        using var restore = await client.PostAsJsonAsync($"/api/post/{first.Id}/restore", new RestorePostRequest(null), ct);
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
        using var destroy = await client.DeleteAsync($"/api/post/{first.Id}/destroy", ct);
        Assert.Equal(HttpStatusCode.Conflict, destroy.StatusCode);
        using var fresh = await client.GetAsync("/api/post/list/recyclebin", ct);
        using var clear = await client.DeleteAsync("/api/post/recyclebin?version=" +
            fresh.Headers.GetValues("X-Recycle-Bin-Version").Single(), ct);
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(first.Id, saved.Id);
        Assert.False(saved.IsDeleted);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Null(saved.ScheduledPublishTimeUtc);
        Assert.Equal(2, (await fixture.Store.ReadLogsAsync(ct)).Count());
    }

    [Theory]
    [InlineData("PUT", "/api/schedule/{0}/reschedule")]
    [InlineData("PUT", "/api/schedule/{0}/cancel")]
    [InlineData("PUT", "/api/schedule/{0}/publish")]
    [InlineData("PUT", "/api/schedule/{0}/recycle")]
    [InlineData("PUT", "/api/post/{0}/publish")]
    [InlineData("PUT", "/api/post/{0}/unpublish")]
    [InlineData("DELETE", "/api/post/{0}/recycle")]
    [InlineData("PUT", "/api/post/drafts/{0}/recycle")]
    [InlineData("POST", "/api/post/{0}/restore", true)]
    [InlineData("DELETE", "/api/post/{0}/destroy", true)]
    public async Task StalePostWrite_ReturnsConflictAndPreservesWinningWrite(string method, string route, bool recycled = false)
    {
        var ct = TestContext.Current.CancellationToken;
        var intercept = new BeforePostWrite();
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct,
            configureServices: services => services.ConfigureDbContext<ActivityLogTestStore.TestBlogDbContext>(options => options.AddInterceptors(intercept)),
            additionalControllers: [typeof(ScheduleController), typeof(PostController), typeof(RecycleBinController)]);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = B4HttpPost("Scheduled article", "scheduled-article", DateTime.UtcNow.AddMinutes(-1));
        post.IsDeleted = recycled;
        var draftRecycle = route == "/api/post/drafts/{0}/recycle";
        var manual = draftRecycle || route is "/api/post/{0}/publish" or "/api/post/{0}/unpublish";
        if (manual || recycled) post.ScheduledPublishTimeUtc = null;
        if (route == "/api/post/{0}/unpublish")
        {
            post.PostStatus = PostStatus.Published;
            post.PubDateUtc = DateTime.UtcNow.AddDays(-1);
        }
        var initialStatus = post.PostStatus;
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        intercept.CommitCompetingWrite = async token =>
        {
            if (manual)
            {
                post.Title = "Winning edit";
                post.LastModifiedUtc = post.LastModifiedUtc?.AddMinutes(1);
                await db.SaveChangesAsync(token);
            }
            else if (recycled)
            {
                post.IsDeleted = false;
                await db.SaveChangesAsync(token);
            }
            else
            {
                var commands = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
                Assert.Equal(1, await commands.SendAsync(new PublishScheduledPostCommand(), cancellationToken: token));
            }
        };

        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        await AddPageToken(client, ct);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(CultureInfo.InvariantCulture, route, post.Id));
        if (route.StartsWith("/api/schedule/", StringComparison.Ordinal))
            request.Content = JsonContent.Create(new ScheduleChangeRequest(post.ScheduledPublishTimeUtc,
                post.LastModifiedUtc, DateTime.UtcNow.AddDays(1), "UTC"));
        if (method == "POST") request.Content = JsonContent.Create(new RestorePostRequest(post.DeletedAtUtc));
        if (draftRecycle) request.Content = JsonContent.Create(new RecycleDraftRequest(post.LastModifiedUtc));
        var wake = scope.ServiceProvider.GetRequiredService<ScheduledPublishWakeUp>().GetWakeToken();
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False(wake.IsCancellationRequested);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal(409, problem.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.RootElement.GetProperty("detail").GetString()));
        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.False(saved.IsDeleted);
        Assert.Equal(recycled || manual ? initialStatus : PostStatus.Published, saved.PostStatus);
        if (manual) Assert.Equal("Winning edit", saved.Title);
        var logs = await fixture.Store.ReadLogsAsync(ct);
        if (recycled || manual) Assert.Empty(logs);
        else Assert.Equal("post.automatically-published", Assert.Single(logs).EventKey);
    }

    private sealed class BeforePostWrite : DbTransactionInterceptor, ISaveChangesInterceptor
    {
        public Func<CancellationToken, Task>? CommitCompetingWrite { get; set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            await CompeteAsync(eventData, cancellationToken);
            return result;
        }

        public async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await CompeteAsync(eventData, cancellationToken);
            return result;
        }

        private async Task CompeteAsync(DbContextEventData eventData, CancellationToken cancellationToken)
        {
            if (CommitCompetingWrite is { } commit && eventData.Context!.ChangeTracker.Entries<PostEntity>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            {
                CommitCompetingWrite = null;
                await commit(cancellationToken);
            }
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    [InlineData("fr-FR")]
    public async Task AutomaticPublication_DetachedRenameDeleteSnapshots_KeepLocalizedFilterListDetailIdentityAndOccurrence(string culture)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(0, ct);
        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var occurrence = new DateTime(2026, 7, 1, 0, 0, 2, DateTimeKind.Utc);
        const string title = "<script>B4-detached title</script>";
        var first = B4HttpPost(title, "rename", occurrence.AddSeconds(-2));
        var second = B4HttpPost(title, "delete", occurrence.AddSeconds(-3));
        db.Post.AddRange(first, second);
        await db.SaveChangesAsync(ct);
        ScheduledPostsPublishedEvent? captured = null;
        var events = new Mock<IEventMediator>();
        events.Setup(m => m.PublishAsync(It.IsAny<ScheduledPostsPublishedEvent>(), It.IsAny<EventMediationSettings>(), It.IsAny<CancellationToken>()))
            .Callback((ScheduledPostsPublishedEvent item, EventMediationSettings _, CancellationToken _) => captured = item)
            .Returns(Task.CompletedTask);
        var feature = new PublishScheduledPostCommandHandler(db, new B4HttpTimeProvider(occurrence), events.Object,
            NullLogger<PublishScheduledPostCommandHandler>.Instance);
        Assert.Equal(2, await feature.HandleAsync(new(), ct));
        Assert.NotNull(captured);
        first.Title = "B4-live renamed title";
        db.Post.Remove(second);
        await db.SaveChangesAsync(ct);

        await scope.ServiceProvider.GetRequiredService<IEventMediator>().PublishAsync(captured, cancellationToken: ct);

        Assert.Equal("B4-live renamed title", (await db.Post.AsNoTracking().SingleAsync(ct)).Title);
        Assert.False(await db.Post.AnyAsync(post => post.Id == second.Id, ct));
        var rows = await fixture.Store.ReadLogsAsync(ct);
        Assert.Equal(2, rows.Count);
        using var client = fixture.App.GetTestClient();
        client.DefaultRequestHeaders.Add("X-B1-User", "admin");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<Program>>();
            var label = localizer["Post automatically published"].Value;
            using var filters = JsonDocument.Parse(await client.GetStringAsync("/api/activitylog/eventtypes", ct));
            var group = Assert.Single(filters.RootElement.EnumerateArray(),
                value => value.GetProperty("label").GetString() == localizer["Posts"].Value);
            var filter = Assert.Single(group.GetProperty("items").EnumerateArray(),
                value => value.GetProperty("key").GetString() == "post.automatically-published");
            Assert.Equal(label, filter.GetProperty("label").GetString());
            if (culture != "en-US") Assert.NotEqual("Post automatically published", label);
            using var list = JsonDocument.Parse(await client.GetStringAsync(
                "/api/activitylog/list?pageSize=10&eventKeys=post.automatically-published", ct));
            Assert.Equal(2, list.RootElement.GetProperty("totalItemCount").GetInt32());
            var items = list.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(rows.Select(row => row.Id).Order(), items.Select(item => item.GetProperty("id").GetInt64()).Order());
            foreach (var item in items)
            {
                Assert.Equal("post.automatically-published", item.GetProperty("eventKey").GetString());
                Assert.Equal("System", item.GetProperty("actorKind").GetString());
                Assert.Equal(localizer["System"].Value, item.GetProperty("actor").GetString());
                Assert.Equal(label + ": " + title, item.GetProperty("summary").GetString());
                Assert.Equal(occurrence, item.GetProperty("eventTimeUtc").GetDateTime());
                using var detail = JsonDocument.Parse(await client.GetStringAsync($"/api/activitylog/{item.GetProperty("id").GetInt64()}/metadata", ct));
                var value = detail.RootElement;
                var row = Assert.Single(rows, row => row.Id == item.GetProperty("id").GetInt64());
                Assert.Equal("post.automatically-published", value.GetProperty("eventKey").GetString());
                Assert.Equal(label, value.GetProperty("heading").GetString());
                Assert.Equal(title, value.GetProperty("targetDisplayName").GetString());
                Assert.Equal(row.TargetId, value.GetProperty("targetId").GetString());
                Assert.Contains(row.TargetId, new[] { first.Id.ToString(), second.Id.ToString() });
                Assert.Equal(occurrence, value.GetProperty("eventTimeUtc").GetDateTime());
                Assert.Equal("System", value.GetProperty("actorKind").GetString());
                Assert.Equal(localizer["System"].Value, value.GetProperty("actor").GetString());
                Assert.Equal(JsonValueKind.Null, value.GetProperty("ipAddress").ValueKind);
                Assert.Equal(JsonValueKind.Null, value.GetProperty("userAgent").ValueKind);
                var field = Assert.Single(value.GetProperty("fields").EnumerateArray());
                Assert.Equal("PostId", field.GetProperty("key").GetString());
                Assert.Equal(localizer["Post ID"].Value, field.GetProperty("label").GetString());
                Assert.Equal(Guid.Parse(row.TargetId!), field.GetProperty("value").GetGuid());
            }
            var page = await client.GetStringAsync("/admin/activitylogs", ct);
            Assert.Contains("x-text=\"log.summary\"", page);
            Assert.Contains("x-text=\"currentDetail.targetDisplayName\"", page);
            Assert.DoesNotContain("x-html=\"currentDetail.targetDisplayName\"", page);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    private static PostEntity B4HttpPost(string title, string slug, DateTime due) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Slug = slug,
        Author = "B4 author",
        PostContent = "B4 body not audited",
        ContentAbstract = "B4 abstract not audited",
        PostStatus = PostStatus.Draft,
        ScheduledPublishTimeUtc = due,
        CreateTimeUtc = due.AddDays(-1),
        LastModifiedUtc = due.AddHours(-1),
        ContentType = "html",
        ContentLanguageCode = "en-us",
        IsFeedIncluded = true
    };

    private sealed class B4HttpTimeProvider(DateTime occurrence) : TimeProvider
    {
        private int _calls;
        public override DateTimeOffset GetUtcNow() => new(_calls++ == 0 ? occurrence.AddSeconds(-2) : occurrence);
    }
}
