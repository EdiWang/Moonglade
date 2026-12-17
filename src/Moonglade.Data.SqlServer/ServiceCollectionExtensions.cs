using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Moonglade.Data.SqlServer;


public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSqlServerStorage(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextFactory<SqlServerBlogDbContext>(options => options
                .UseSqlServer(connectionString, builder =>
                {
                    builder.EnableRetryOnFailure(3, TimeSpan.FromSeconds(30), null);
                }).
                EnableDetailedErrors());

        services.AddScoped<BlogDbContext>(sp => sp.GetRequiredService<SqlServerBlogDbContext>());

        return services;
    }
}
