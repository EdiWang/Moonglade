using Microsoft.AspNetCore.Localization;
using System.Globalization;

namespace Moonglade.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LanguageController(ILogger<LanguageController> logger) : ControllerBase
{
    [HttpPost("set")]
    public IActionResult SetLanguage([FromForm] string culture, [FromForm] string returnUrl)
    {
        if (string.IsNullOrWhiteSpace(culture))
            return BadRequest("Culture parameter is required");

        CultureInfo cultureInfo;
        try
        {
            cultureInfo = new CultureInfo(culture.Trim());
        }
        catch (CultureNotFoundException)
        {
            return BadRequest("Invalid culture format");
        }

        if (cultureInfo.Name.Length == 0)
            return BadRequest("Invalid culture format");

        if (!Url.IsLocalUrl(returnUrl))
        {
            if (!string.IsNullOrWhiteSpace(returnUrl))
                logger.LogWarning("Non-local return URL attempted: {ReturnUrl}", returnUrl);
            returnUrl = "~/";
        }

        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(cultureInfo)),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                HttpOnly = false,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps
            });

        logger.LogInformation("Language set to {Culture} for user, redirecting to {ReturnUrl}",
            cultureInfo.Name, returnUrl);
        return LocalRedirect(returnUrl);
    }
}
