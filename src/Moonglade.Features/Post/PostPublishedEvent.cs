using LiteBus.Events.Abstractions;

namespace Moonglade.Features.Post;

public sealed record PostPublication(Guid PostId, string RouteLink, string PostContent,
    bool IsFirstPublication, DateTime? PreviousModifiedUtc);

public sealed record PostPublishedEvent(PostPublication Post) : IEvent;
