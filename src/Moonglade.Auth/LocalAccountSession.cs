using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace Moonglade.Auth;

public static class LocalAccountSession
{
    internal const string NewSessionParameter = "Moonglade.NewAccountSession";

    public static Task SignInNewSessionAsync(this HttpContext context, ClaimsPrincipal principal)
    {
        var properties = new AuthenticationProperties();
        properties.SetParameter(NewSessionParameter, true);
        return context.SignInAsync(BlogAuthSchemas.Local, principal, properties);
    }
}
