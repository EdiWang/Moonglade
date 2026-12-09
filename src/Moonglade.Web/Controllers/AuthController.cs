using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Moonglade.ActivityLog;
using Moonglade.Web.Services;

namespace Moonglade.Web.Controllers;

[Route("auth")]
public class AuthController(ICommandMediator commandMediator, ILogger<AuthController> logger) : ControllerBase
{
    [HttpGet("signout")]
    public async Task<IActionResult> SignOut(int nounce = 996)
    {
        var principal = User;
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignOutAsync(BlogAuthSchemas.LocalAccountSetup);
        await HttpContext.SignOutAsync(BlogAuthSchemas.LocalAccountTwoFactor);
        await HttpContext.SignOutAsync(BlogAuthSchemas.TemporaryPasswordChange);
        if (principal.Identity?.IsAuthenticated == true)
            await ActivityLogDispatcher.SendForRequestAsync(commandMediator, logger, HttpContext,
                ActivityEvents.AccountSignedOut, null, principal: principal);
        return RedirectToPage("/Index");
    }

    [AllowAnonymous]
    [HttpGet("/account/accessdenied")]
    [HttpGet("accessdenied")]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Content("Access Denied");
    }

    [Authorize(Policy = BlogAuthSchemas.AdministratorPolicy)]
    [HttpGet("me")]
    public IActionResult Me()
    {
        return Ok(new CurrentUserResponse(User.Identity?.Name ?? "Anonymous"));
    }
}

file sealed record CurrentUserResponse(string UserName);
