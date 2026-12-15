using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Moonglade.Features.Page;

namespace Moonglade.Web.Filters;

public sealed class PageWriteConflictAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not (PageSlugConflictException or PageChangedException or DbUpdateConcurrencyException)) return;

        var services = context.HttpContext.RequestServices;
        var localizer = services.GetRequiredService<IStringLocalizer<Program>>();
        var factory = services.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, StatusCodes.Status409Conflict,
            detail: context.Exception is PageSlugConflictException
                ? localizer["This slug is already in use. Check the recycle bin or choose another slug."]
                : localizer["The page has changed. Reload and try again."]);
        context.Result = new ConflictObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        context.ExceptionHandled = true;
    }
}
