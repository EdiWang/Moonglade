using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;

namespace Moonglade.Web.Filters;

public sealed class PostWriteConflictAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var binChanged = context.Exception is RecycleBinChangedException;
        var postChanged = context.Exception is PostChangedException ||
            context.Exception is DbUpdateConcurrencyException { Entries.Count: > 0 } exception &&
            exception.Entries.All(entry => entry.Entity is PostEntity or PostCategoryEntity or PostTagEntity);
        if (!binChanged && !postChanged) return;

        var services = context.HttpContext.RequestServices;
        var localizer = services.GetRequiredService<IStringLocalizer<Program>>();
        var factory = services.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, StatusCodes.Status409Conflict,
            detail: binChanged ? localizer["The recycle bin changed. Review the list and try again."] :
                localizer["The post changed. Reload the page to see its current state."]);
        context.Result = new ConflictObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        context.ExceptionHandled = true;
    }
}
