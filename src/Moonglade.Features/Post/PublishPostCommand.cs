using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Post;

public record PublishPostCommand(Guid Id) : ICommand;

public class PublishPostCommandHandler(
    BlogDbContext db,
    ILogger<PublishPostCommandHandler> logger,
    IEventMediator eventMediator
    ) : ICommandHandler<PublishPostCommand>
{
    public async Task HandleAsync(PublishPostCommand request, CancellationToken ct)
    {
        var post = await db.Post.FindAsync([request.Id], ct);
        if (post == null || post.ScheduledPublishTimeUtc.HasValue) throw new PostChangedException(request.Id);

        await PostEntityHelper.PublishNowAsync(db, post, DateTime.UtcNow, eventMediator, logger, ct);

        logger.LogInformation("Post [{PostId}] Published", request.Id);
    }
}
