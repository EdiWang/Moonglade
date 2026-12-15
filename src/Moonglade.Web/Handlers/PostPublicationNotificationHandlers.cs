using LiteBus.Events.Abstractions;
using Moonglade.Features.Post;
using Moonglade.Web.Services;

namespace Moonglade.Web.Handlers;

public sealed class PostPublishedEventHandler(IBlogConfig blogConfig, IHttpContextAccessor accessor,
    PostPublicationDispatcher dispatcher) : IEventHandler<PostPublishedEvent>
{
    public Task HandleAsync(PostPublishedEvent request, CancellationToken ct)
    {
        var root = accessor.HttpContext is { } context ? UrlHelper.ResolveRootUrl(context, null) : null;
        dispatcher.Dispatch(request.Post, blogConfig.Capture(), root);
        return Task.CompletedTask;
    }
}

public sealed class ScheduledPublicationNotificationHandler(IBlogConfig blogConfig,
    PostPublicationDispatcher dispatcher) : IEventHandler<ScheduledPostsPublishedEvent>
{
    public Task HandleAsync(ScheduledPostsPublishedEvent request, CancellationToken ct)
    {
        var settings = blogConfig.Capture();
        foreach (var post in request.Posts)
        {
            dispatcher.Dispatch(post.Publication, settings, requestRoot: null);
        }

        return Task.CompletedTask;
    }
}
