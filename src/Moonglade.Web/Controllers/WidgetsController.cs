using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Moonglade.ActivityLog;
using Moonglade.Widgets;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class WidgetsController(
    WidgetCacheInvalidator widgetCache,
    IQueryMediator queryMediator,
    ICommandMediator commandMediator,
    ILogger<WidgetsController> logger) : BlogControllerBase(commandMediator, logger)
{
    [HttpPost("preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Preview(WidgetCollectionRequest request, [FromQuery] bool dark = false)
    {
        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), ModelState)
        {
            Model = request.Materialize()
        };
        viewData["WidgetPreviewDark"] = dark;
        return new ViewResult
        {
            ViewName = "/Pages/Shared/_WidgetPreviewDocument.cshtml",
            ViewData = viewData,
            ContentType = "text/html; charset=utf-8"
        };
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Collection(CancellationToken ct)
    {
        var widgets = await queryMediator.QueryAsync(new ListWidgetsQuery(), ct);
        return Ok(new WidgetCollection(widgets.Select(WidgetSnapshot.From).ToArray()));
    }

    [HttpPut]
    public async Task<IActionResult> Save(WidgetCollectionRequest request, CancellationToken ct)
    {
        var saved = await CommandMediator.SendAsync(new SaveWidgetCollectionCommand(request), ct);
        widgetCache.Invalidate();

        foreach (var change in saved.Changes)
        {
            var eventKey = change.Kind switch
            {
                WidgetChangeKind.Created => ActivityEvents.WidgetCreated,
                WidgetChangeKind.Updated => ActivityEvents.WidgetUpdated,
                _ => ActivityEvents.WidgetDeleted
            };
            var details = change.Kind == WidgetChangeKind.Deleted
                ? ActivityLogDetails.Create(("WidgetId", change.Id))
                : ActivityLogDetails.Create(("WidgetId", change.Id), ("WidgetType", change.WidgetType));
            await LogActivityAsync(eventKey, change.Title, details, change.Id.ToString());
        }

        return Ok(saved.Collection);
    }
}
