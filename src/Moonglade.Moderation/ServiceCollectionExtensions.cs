using Microsoft.Extensions.DependencyInjection;

namespace Moonglade.Moderation;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddContentModerator(this IServiceCollection services)
    {
        services.AddScoped<IModeratorService, MoongladeModeratorService>();

        return services;
    }
}
