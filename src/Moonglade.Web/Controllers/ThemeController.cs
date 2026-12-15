using LiteBus.Commands.Abstractions;
using Moonglade.ActivityLog;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Moonglade.Web.Controllers;

[Route("api/[controller]")]
public class ThemeController(
    ICommandMediator commandMediator,
    ThemeCacheInvalidator themes,
    IBlogConfig settings,
    ConfigurationWriteGate writeGate,
    ILogger<ThemeController> logger) : BlogControllerBase(commandMediator, logger)
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateThemeRequest request)
    {
        // AccentColor2 = AccentColor Lighten by 20%
        double percentage = 0.2;
        string accentColor2 = ThemeFactory.LightenColor(request.AccentColor, percentage);

        var dic = new Dictionary<string, string>
        {
            { "--accent-color1", request.AccentColor },
            { "--accent-color2", accentColor2 }
        };

        var id = await CommandMediator.SendAsync(new CreateThemeCommand(request.Name, dic));
        if (id == -1) return Conflict("Theme with same name already exists");
        themes.Invalidate();

        await LogActivityAsync(
            ActivityEvents.ThemeCreated,
            request.Name,
            ActivityLogDetails.Create(
                ("ThemeId", id),
                ("AccentColor", request.AccentColor)),
            targetId: id.ToString(CultureInfo.InvariantCulture));

        return Ok(id);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([Range(1, int.MaxValue)] int id)
    {
        OperationCode oc;
        int activeId;
        await writeGate.WaitAsync(HttpContext.RequestAborted);
        try
        {
            activeId = settings.Capture().AppearanceSettings.ThemeId;
            oc = await CommandMediator.SendAsync(new DeleteThemeCommand(id, activeId), HttpContext.RequestAborted);
        }
        finally
        {
            writeGate.Release();
        }

        if (oc == OperationCode.Done)
        {
            themes.Invalidate();
            await LogActivityAsync(
                ActivityEvents.ThemeDeleted,
                $"Theme #{id.ToString(CultureInfo.InvariantCulture)}",
                ActivityLogDetails.Create(("ThemeId", id)),
                targetId: id.ToString(CultureInfo.InvariantCulture));
        }

        return oc switch
        {
            OperationCode.ObjectNotFound => NotFound(),
            OperationCode.Canceled when id == activeId => Conflict("The theme is in use."),
            OperationCode.Canceled => BadRequest("Can not delete system theme"),
            _ => NoContent()
        };
    }
}
