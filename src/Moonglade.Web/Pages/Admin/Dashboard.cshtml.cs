using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moonglade.Data.DTO;
using Moonglade.Features.Comment;
using Moonglade.Features.Dashboard;
using Moonglade.Web.Rendering;

namespace Moonglade.Web.Pages.Admin;

public class DashboardModel(IQueryMediator queryMediator, IBlogConfig blogConfig) : PageModel
{
    public DashboardStats Stats { get; private set; } = default!;
    public int SelectedDays { get; private set; }
    public bool ShowViews { get; private set; }
    public bool ShowComments { get; private set; }
    public int? UnpublishedCommentCount { get; private set; }
    public bool SchedulerEnabled { get; private set; }

    public string GetPublicUrl(DashboardPublishedPost post)
    {
        var date = post.DateUtc;
        if (string.IsNullOrWhiteSpace(post.Slug) ||
            !string.Equals(post.RouteLink, UrlHelper.GenerateRouteLink(date, post.Slug), StringComparison.Ordinal))
        {
            return null;
        }

        return Url.Page("/Post", new RouteValueDictionary
        {
            ["year"] = date.Year,
            ["month"] = date.Month,
            ["day"] = date.Day,
            ["slug"] = post.Slug
        });
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var settings = ViewData.CaptureSettings(blogConfig);
        SelectedDays = int.TryParse(Request.Query["days"], out var days) && DashboardReading.Periods.Contains(days)
            ? days
            : DashboardReading.DefaultDays;
        ShowViews = settings.ContentSettings.EnableViewCount;
        ShowComments = settings.CommentSettings.EnableComments &&
                       settings.CommentSettings.CommentProvider == CommentProvider.BuiltIn;
        SchedulerEnabled = settings.AdvancedSettings.EnablePostScheduler;
        if (ShowComments)
        {
            var counts = await queryMediator.QueryAsync(
                new CountCommentStatusesQuery(new CommentFilter { Inbox = true }), cancellationToken);
            UnpublishedCommentCount = counts.Unpublished;
        }

        Stats = await queryMediator.QueryAsync(
            new GetDashboardStatsQuery(IncludeViews: ShowViews, IncludeComments: ShowComments), cancellationToken);
    }
}
