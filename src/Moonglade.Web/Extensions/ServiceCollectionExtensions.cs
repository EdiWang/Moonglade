using Edi.AspNetCore.Utils.Filters;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Queries;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Data.Exporting;
using Moonglade.Data.PostgreSql;
using Moonglade.Data.SqlServer;
using Moonglade.Email;
using Moonglade.Email.Core;
using Moonglade.Features.Post;
using Moonglade.IndexNow.Client;
using Moonglade.Moderation;
using Moonglade.Setup;
using Moonglade.Syndication;
using Moonglade.Web.Services;
using Moonglade.Webmention;
using Moonglade.Widgets;
using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Moonglade.Web.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMoongladeWebServices(
        this IServiceCollection services,
        IConfiguration configuration,
        List<CultureInfo> cultures)
    {
        var configureOutboxStorage = services.AddMoongladeDatabase(configuration);
        var email = services.AddMoongladeEmail(configuration);
        services.AddMoongladeLiteBus(configureOutboxStorage, configuration.GetSection("LiteBus:Outbox"), email);
        services.AddSingleton<PostCacheInvalidator>();
        services.AddSingleton<PageCacheInvalidator>();
        services.AddSingleton<WidgetCacheInvalidator>();
        services.AddSingleton<ThemeCacheInvalidator>();
        services.AddSingleton<AvatarCacheInvalidator>();
        services.AddHttpClient();
        services.AddOptions().AddHttpContextAccessor();
        services.AddMoongladePageCacheOptions(configuration);
        services.AddMoongladeLocalization();
        services.AddMoongladeControllers();
        services.AddMoongladeRazorPages();
        services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));
        services.AddMoongladeAntiforgery();
        services.AddMoongladeRequestLocalization(cultures);
        services.AddMoongladeRouteOptions();
        services.AddMoongladeResponseCompression();
        services.AddMoongladeHealthChecks();
        services.AddMoongladeProblemDetails();
        services.AddMoongladeLocalAccountRateLimiting(configuration);
        services.AddMoongladeCommentRateLimiting(configuration);
        services.AddMoongladeCommentSubmissionGuard(configuration);
        services.AddMoongladeCoreServices(configuration);
        services.AddMoongladeInitializers();
        services.AddSingleton<ImageUploadValidator>();

        return services;
    }

    public static IServiceCollection AddMoongladePageCacheOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PageCacheOptions>()
            .Bind(configuration)
            .Validate(options => options.PostCacheMinutes > 0, "PostCacheMinutes must be a positive integer.")
            .Validate(options => options.PagesCacheMinutes > 0, "PagesCacheMinutes must be a positive integer.")
            .Validate(options => options.WidgetCacheMinutes > 0, "WidgetCacheMinutes must be a positive integer.")
            .ValidateOnStart();

        return services;
    }

    private static IServiceCollection AddMoongladeResponseCompression(this IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
            [
                "application/atom+xml",
                "application/manifest+json",
                "application/rdf+xml",
                "application/rss+xml"
            ]);
        });

        services.Configure<BrotliCompressionProviderOptions>(options =>
        {
            options.Level = CompressionLevel.Fastest;
        });
        services.Configure<GzipCompressionProviderOptions>(options =>
        {
            options.Level = CompressionLevel.Fastest;
        });

        return services;
    }

    private static IServiceCollection AddMoongladeLiteBus(
        this IServiceCollection services,
        Action<EfCoreOutboxStorageModuleBuilder> configureOutboxStorage,
        IConfigurationSection outboxSettings,
        EmailCapabilityStatus email)
    {
        var assemblies = new[]
        {
            typeof(ListActivityLogsQuery).Assembly,
            typeof(ListConfigurationsQuery).Assembly,
            typeof(ExportPageDataCommand).Assembly,
            typeof(CommentEvent).Assembly,
            typeof(CreatePostCommand).Assembly,
            typeof(GetRssStringQuery).Assembly,
            typeof(GetSiteThemeStyleSheetQuery).Assembly,
            typeof(Program).Assembly,
            typeof(ListMentionsQuery).Assembly,
            typeof(ListWidgetsQuery).Assembly
        };

        services.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(_ => { });
            liteBus.AddOutbox(outbox =>
            {
                outbox.UseEntityFrameworkCoreStorage(configureOutboxStorage);
                outbox.RegisterEmailContracts();
                outbox.EnableCleanup(cleanup =>
                {
                    cleanup.Retention = TimeSpan.FromDays(30);
                    outboxSettings.GetSection("Cleanup").Bind(cleanup);
                });

                if (!email.IsAvailable) return;

                outbox.UseInProcessDispatch();
                var processor = new OutboxProcessorOptions
                {
                    Retry = new() { MaxAttempts = 3, InitialDelay = TimeSpan.FromMinutes(1) }
                };
                outboxSettings.GetSection("Processor").Bind(processor);
                outbox.UseProcessorOptions(processor with
                {
                    Retry = processor.Retry with { IsPermanentFailure = EmailDeliveryFailureClassifier.IsPermanentFailure }
                });
                outbox.EnableOutboxProcessor(host =>
                {
                    host.PollInterval = TimeSpan.FromSeconds(30);
                    outboxSettings.GetSection("Host").Bind(host);
                });
            });

            foreach (var assembly in assemblies)
            {
                liteBus.AddCommands(m => m.RegisterFromAssembly(assembly));
                liteBus.AddQueries(m => m.RegisterFromAssembly(assembly));
                liteBus.AddEvents(m => m.RegisterFromAssembly(assembly));
            }
        });

        return services;
    }

    private static IServiceCollection AddMoongladeLocalization(this IServiceCollection services)
    {
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        return services;
    }

    private static IServiceCollection AddMoongladeControllers(this IServiceCollection services)
    {
        services.AddControllers(options =>
            {
                options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
                options.Filters.Add<ProblemDetailsResultFilter>();
                options.Filters.Add<BlogSettingsFilter>();
            })
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        return services;
    }

    public static IServiceCollection AddMoongladeRazorPages(this IServiceCollection services)
    {
        services.AddRazorPages()
            .AddDataAnnotationsLocalization(options =>
                options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(Program)))
            .AddRazorPagesOptions(options =>
            {
                options.Conventions.AddPageRoute("/Admin/Dashboard", "admin");
                options.Conventions.AddFolderApplicationModelConvention("/Admin", page =>
                {
                    if (!page.HandlerTypeAttributes.OfType<IAuthorizeData>().Any(authorization => authorization.Policy is
                        BlogAuthSchemas.ContentManagementPolicy or BlogAuthSchemas.CollaboratorSelfServicePolicy))
                    {
                        page.EndpointMetadata.Add(new AuthorizeAttribute(BlogAuthSchemas.AdministratorPolicy));
                    }
                });
            })
            .AddViewOptions(options =>
            {
                // Fix '__Invariant' form input rendering issue
                options.HtmlHelperOptions.FormInputRenderMode = FormInputRenderMode.AlwaysUseCurrentCulture;
            });

        return services;
    }

    private static IServiceCollection AddMoongladeAntiforgery(this IServiceCollection services)
    {
        services.AddAntiforgery(options =>
        {
            const string csrfName = "CSRF-TOKEN-MOONGLADE";
            options.Cookie.Name = $"X-{csrfName}";
            options.FormFieldName = $"{csrfName}-FORM";
            options.HeaderName = "XSRF-TOKEN";
        });

        return services;
    }

    private static IServiceCollection AddMoongladeRequestLocalization(this IServiceCollection services, List<CultureInfo> cultures)
    {
        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.DefaultRequestCulture = new("en-US");
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
        });

        return services;
    }

    private static IServiceCollection AddMoongladeRouteOptions(this IServiceCollection services)
    {
        services.Configure<RouteOptions>(options =>
        {
            options.LowercaseUrls = true;
            options.AppendTrailingSlash = false;
        });

        return services;
    }

    private static IServiceCollection AddMoongladeHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck(
                "self",
                () => HealthCheckResult.Healthy("Application is running"),
                tags: [MoongladeHealthCheckOptions.LivenessTag])
            .AddDbContextCheck<BlogDbContext>(
                "database",
                tags: [MoongladeHealthCheckOptions.ReadinessTag]);

        return services;
    }

    private static IServiceCollection AddMoongladeProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Instance = context.HttpContext.Request.Path;
                context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
            };
        });

        return services;
    }

    private static IServiceCollection AddMoongladeCommentRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CommentRateLimitOptions>()
            .Bind(configuration.GetSection(CommentRateLimitOptions.SectionName))
            .Validate(options => !options.Enabled || options.PermitLimit > 0, "CommentRateLimit:PermitLimit must be greater than 0 when rate limiting is enabled.")
            .Validate(options => !options.Enabled || options.WindowMinutes > 0, "CommentRateLimit:WindowMinutes must be greater than 0 when rate limiting is enabled.")
            .ValidateOnStart();

        services.AddSingleton<CommentRateLimitPolicy>();
        services.AddRateLimiter(options =>
        {
            options.AddPolicy<string, CommentRateLimitPolicy>(CommentRateLimitPolicy.PolicyName);
        });

        return services;
    }

    private static IServiceCollection AddMoongladeLocalAccountRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LocalAccountRateLimitOptions>()
            .Bind(configuration.GetSection(LocalAccountRateLimitOptions.SectionName))
            .Validate(options => !options.Enabled || options.PermitLimit > 0, "Authentication:LocalAccountRateLimit:PermitLimit must be greater than 0 when rate limiting is enabled.")
            .Validate(options => !options.Enabled || options.WindowMinutes > 0, "Authentication:LocalAccountRateLimit:WindowMinutes must be greater than 0 when rate limiting is enabled.")
            .ValidateOnStart();

        services.AddSingleton<LocalAccountRateLimitPolicy>();
        services.AddRateLimiter(options =>
        {
            options.AddPolicy<string, LocalAccountRateLimitPolicy>(LocalAccountRateLimitPolicy.PolicyName);
        });

        return services;
    }

    private static IServiceCollection AddMoongladeCommentSubmissionGuard(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CommentSubmissionGuardOptions>(configuration.GetSection(CommentSubmissionGuardOptions.SectionName));
        services.AddSingleton<CommentSubmissionGuard>();

        return services;
    }

    private static IServiceCollection AddMoongladeCoreServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddWebmention(configuration);

        services.AddSyndication()
                .AddInMemoryCacheAside()
                .AddBlogConfig()
                .AddMoongladeAuthentication(configuration)
                .AddImageStorage(configuration);

        services.AddIndexNowClient(configuration.GetSection("IndexNow"));
        services.AddScoped<WidgetCollectionGate>();
        services.AddContentModerator();

        services.AddSingleton<ScheduledPublishWakeUp>();
        services.AddHostedService<ScheduledPublishService>();

        services.AddOptions<CannonServiceOptions>()
                .Bind(configuration.GetSection(CannonServiceOptions.SectionName))
                .Validate(options => options.QueueCapacity > 0, "CannonService:QueueCapacity must be greater than 0.")
                .ValidateOnStart();
        services.AddSingleton<CannonService>();
        services.AddSingleton<PostPublicationDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<CannonService>());

        return services;
    }

    public static IServiceCollection AddMoongladeAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBlogAuthentication(configuration);
        services.Configure<CookieAuthenticationOptions>(BlogAuthSchemas.Local, options =>
            options.Events.OnSignedIn = static context =>
            {
                var requestServices = context.HttpContext.RequestServices;
                return ActivityLogDispatcher.SendForRequestAsync(
                    requestServices.GetRequiredService<ICommandMediator>(),
                    requestServices.GetRequiredService<ILogger<LocalAccountCookieEvents>>(),
                    context.HttpContext, ActivityEvents.AccountSignedIn, null, principal: context.Principal);
            });
        return services;
    }

    private static Action<EfCoreOutboxStorageModuleBuilder> AddMoongladeDatabase(
        this IServiceCollection services, IConfiguration configuration)
    {
        var connStr = configuration.GetConnectionString("MoongladeDatabase");
        var dbType = configuration.GetConnectionString("DatabaseProvider")
            ?? throw new InvalidOperationException("ConnectionStrings:DatabaseProvider is not configured.");

        if (string.Equals(dbType, "postgresql", StringComparison.OrdinalIgnoreCase))
        {
            services.AddPostgreSqlStorage(connStr!);
            return PostgreSqlBlogDbContext.ConfigureOutboxStorage;
        }

        if (string.Equals(dbType, "sqlserver", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSqlServerStorage(connStr!);
            return SqlServerBlogDbContext.ConfigureOutboxStorage;
        }

        throw new NotSupportedException($"Unknown database type '{dbType}', please check connection string.");
    }

    private static IServiceCollection AddMoongladeInitializers(this IServiceCollection services)
    {
        services.AddTransient<SiteIconBuilder>();
        services.AddScoped<ConfigInitializer>();
        services.AddScoped<StartUpInitializer>();

        return services;
    }
}
