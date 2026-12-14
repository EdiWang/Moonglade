using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Web.Pages.Admin;
using Moonglade.Web.Tests.TestSupport;

namespace Moonglade.Web.Tests.Pages.Admin;

public class DashboardTests
{
    [Theory]
    [InlineData(true, true, CommentProvider.BuiltIn, true, "", 28)]
    [InlineData(false, true, CommentProvider.BuiltIn, true, "?days=7", 7)]
    [InlineData(true, true, CommentProvider.ThirdParty, false, "?days=90", 90)]
    [InlineData(true, false, CommentProvider.BuiltIn, true, "?days=365", 28)]
    [InlineData(true, true, CommentProvider.BuiltIn, false, "?days=invalid", 28)]
    public async Task Dashboard_RespectsMetricSettingsAndBuildsPublicLinksFromUtc(
        bool views, bool comments, CommentProvider provider, bool scheduler, string query, int expectedDays)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct);
        var settings = fixture.Store.Config.Capture();
        fixture.Store.Config.Publish(settings with
        {
            AdvancedSettings = settings.AdvancedSettings with { EnablePostScheduler = scheduler },
            ContentSettings = settings.ContentSettings with { EnableViewCount = views },
            CommentSettings = settings.CommentSettings with { EnableComments = comments, CommentProvider = provider }
        });

        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var date = new DateTime(2026, 1, 31, 23, 59, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();
        db.Post.Add(new PostEntity
        {
            Id = id,
            Title = "Example",
            Slug = "example",
            RouteLink = "2026/1/31/example",
            PostStatus = PostStatus.Published,
            PubDateUtc = date,
            CreateTimeUtc = date,
            IsOutdated = true
        });
        db.PostView.Add(new PostViewEntity { PostId = id, ViewCount = 42, BeginTimeUtc = date });
        db.PostViewDaily.Add(new PostViewDailyEntity
        {
            PostId = id,
            ViewDateUtc = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
            ViewCount = 3
        });
        var withdrawn = new CommentEntity
        {
            Id = Guid.NewGuid(),
            PostId = id,
            CommentContent = "Withdrawn",
            CreateTimeUtc = date,
            IsApproved = true,
            Replies = [new CommentReplyEntity { Id = Guid.NewGuid(), ReplyContent = "Reply", CreateTimeUtc = date }]
        };
        db.Comment.AddRange(withdrawn,
            new CommentEntity { Id = Guid.NewGuid(), PostId = id, CommentContent = "Pending", CreateTimeUtc = date },
            new CommentEntity { Id = Guid.NewGuid(), PostId = id, CommentContent = "Public", CreateTimeUtc = date, IsApproved = true });
        await db.SaveChangesAsync(ct);
        withdrawn.IsApproved = false;
        await db.SaveChangesAsync(ct);

        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.PathBase = "/blog";
        context.Request.QueryString = new QueryString(query);
        context.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "Dashboard"));
        var model = ActivatorUtilities.CreateInstance<DashboardModel>(scope.ServiceProvider);
        model.PageContext = new PageContext
        {
            HttpContext = context,
            RouteData = new RouteData(),
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        };
        await model.OnGetAsync(ct);

        Assert.Equal(expectedDays, model.SelectedDays);
        Assert.Equal(views, model.Stats.Reading is not null);
        if (views)
        {
            var trend = model.Stats.Reading.Trends.Single(t => t.Days == model.SelectedDays);
            var ranked = Assert.Single(trend.Popular);
            Assert.Equal(ranked, Assert.Single(trend.Outdated));
            Assert.Equal(3, ranked.Views);
            Assert.Equal("/blog/post/2026/1/31/example", model.GetPublicUrl(ranked.Post));
        }
        var post = Assert.Single(model.Stats.RecentPublishedPosts);
        Assert.Equal(views ? 42 : null, post.TotalViews);
        var builtIn = comments && provider == CommentProvider.BuiltIn;
        Assert.Equal(builtIn ? 1 : null, post.ApprovedComments);
        Assert.Equal(builtIn ? 2 : null, model.UnpublishedCommentCount);
        Assert.Equal(scheduler, model.SchedulerEnabled);
        Assert.Equal("/blog/post/2026/1/31/example", model.GetPublicUrl(post));
        Assert.Null(model.GetPublicUrl(post with { RouteLink = null! }));
        Assert.Null(model.GetPublicUrl(post with { RouteLink = "2026/1/31/other" }));
        Assert.Null(model.GetPublicUrl(post with { Slug = "-invalid", RouteLink = "2026/1/31/-invalid" }));
    }
}
