using LiteBus.Queries.Abstractions;
using Moonglade.Features.Tag;

namespace Moonglade.Web.ViewComponents;

public class TagsViewComponent(IQueryMediator queryMediator) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(int count)
    {
        var tags = await queryMediator.QueryAsync(new ListTopTagsQuery(count), HttpContext.RequestAborted);
        return View("/Pages/Components/Tags/Default.cshtml", tags);
    }
}
