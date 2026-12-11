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
    [InlineData(true, true, CommentProvider.BuiltIn)]
    [InlineData(false, true, CommentProvider.BuiltIn)]
    [InlineData(true, true, CommentProvider.ThirdParty)]
    [InlineData(true, false, CommentProvider.BuiltIn)]
    public async Task Dashboard_RespectsMetricSettingsAndBuildsPublicLinksFromUtc(
        bool views, bool comments, CommentProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await ActivityLogHttpFixture.CreateAsync(historyCount: 0, ct: ct);
        var settings = fixture.Store.Config.Capture();
        fixture.Store.Config.Publish(settings with
        {
            ContentSettings = settings.ContentSettings with { EnableViewCount = views },
            CommentSettings = settings.CommentSettings with { EnableComments = comments, CommentProvider = provider }
        });

        using var scope = fixture.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var date = new DateTime(2026, 1, 31, 23, 59, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();
        db.Post.Add(new PostEntity
        {
            Id = id, Title = "Example", Slug = "example", RouteLink = "2026/1/31/example",
            PostStatus = PostStatus.Published, PubDateUtc = date, CreateTimeUtc = date
        });
        db.PostView.Add(new PostViewEntity { PostId = id, ViewCount = 42, BeginTimeUtc = date });
        await db.SaveChangesAsync(ct);

        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.PathBase = "/blog";
        context.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "Dashboard"));
        var model = ActivatorUtilities.CreateInstance<DashboardModel>(scope.ServiceProvider);
        model.PageContext = new PageContext
        {
            HttpContext = context,
            RouteData = new RouteData(),
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        };
        await model.OnGetAsync(ct);

        var post = Assert.Single(model.Stats.RecentPublishedPosts);
        Assert.Equal(views ? 42 : null, post.TotalViews);
        Assert.Equal(comments && provider == CommentProvider.BuiltIn ? 0 : null, post.ApprovedComments);
        Assert.Equal("/blog/post/2026/1/31/example", model.GetPublicUrl(post));
        Assert.Null(model.GetPublicUrl(post with { RouteLink = null! }));
        Assert.Null(model.GetPublicUrl(post with { RouteLink = "2026/1/31/other" }));
        Assert.Null(model.GetPublicUrl(post with { Slug = "-invalid", RouteLink = "2026/1/31/-invalid" }));
    }
}
