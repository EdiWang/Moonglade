using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moonglade.Web.Configuration;
using Moonglade.Web.Extensions;

namespace Moonglade.Web.Tests.Hosting;

public class PageCacheOptionsTests
{
    [Fact]
    public async Task LegacyKeys_ProvideDurationsAndReloadWhenConfigurationChanges()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = CreateHostBuilder();
        using var host = builder.Build();
        await host.StartAsync(ct);

        var options = host.Services.GetRequiredService<IOptionsMonitor<PageCacheOptions>>();
        Assert.Equal(TimeSpan.FromMinutes(11), options.CurrentValue.PostLifetime);
        Assert.Equal(TimeSpan.FromMinutes(17), options.CurrentValue.BlogPageLifetime);
        Assert.Equal(TimeSpan.FromMinutes(23), options.CurrentValue.WidgetLifetime);

        builder.Configuration["WidgetCacheMinutes"] = "31";
        ((IConfigurationRoot)builder.Configuration).Reload();

        Assert.Equal(TimeSpan.FromMinutes(31), options.CurrentValue.WidgetLifetime);
        await host.StopAsync(ct);
    }

    [Theory]
    [InlineData("PostCacheMinutes", null)]
    [InlineData("PagesCacheMinutes", "0")]
    [InlineData("WidgetCacheMinutes", "-1")]
    public async Task MissingOrNonPositiveDuration_PreventsHostStartup(string key, string? value)
    {
        var builder = CreateHostBuilder();
        builder.Configuration[key] = value;
        using var host = builder.Build();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains(key, exception.Message);
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("2147483648")]
    public async Task DurationThatCannotBindToMinutes_PreventsHostStartup(string value)
    {
        var builder = CreateHostBuilder();
        builder.Configuration["PostCacheMinutes"] = value;
        using var host = builder.Build();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("PostCacheMinutes", exception.Message);
    }

    private static HostApplicationBuilder CreateHostBuilder()
    {
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(
            [new("PostCacheMinutes", "11"), new("PagesCacheMinutes", "17"), new("WidgetCacheMinutes", "23")]);
        builder.Services.AddMoongladePageCacheOptions(builder.Configuration);
        return builder;
    }
}
