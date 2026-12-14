using Microsoft.Extensions.DependencyInjection;
using Moonglade.BackgroundServices;
using Moonglade.IndexNow.Client;
using Moonglade.Webmention;

namespace Moonglade.Web.Tests.TestSupport;

internal sealed class PublicationCapture : IWebmentionSender, IIndexNowClient
{
    public List<(string Url, string Body)> Mentions { get; } = [];
    public List<string> Indexed { get; } = [];
    public bool FailFirstMention { get; init; }

    public void Register(IServiceCollection services)
    {
        services.AddSingleton<IWebmentionSender>(this);
        services.AddSingleton<IIndexNowClient>(this);
    }

    public Task SendWebmentionAsync(string postUrl, string postContent)
    {
        Mentions.Add((postUrl, postContent));
        if (FailFirstMention && Mentions.Count == 1) throw new InvalidOperationException("Synthetic sender failure");
        return Task.CompletedTask;
    }

    public Task SendRequestAsync(Uri url)
    {
        Indexed.Add(url.AbsoluteUri);
        return Task.CompletedTask;
    }

    public static async Task DrainAsync(CannonService queue, CancellationToken ct)
    {
        // The single reader reaches this marker only after all preceding sends, including duplicates.
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.FireAsync<IServiceProvider>(_ =>
        {
            drained.SetResult();
            return Task.CompletedTask;
        });
        await queue.StartAsync(ct);
        try
        {
            await drained.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        finally
        {
            await queue.StopAsync(ct);
        }
    }
}
