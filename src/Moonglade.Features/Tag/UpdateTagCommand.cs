#nullable enable

using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Features.Post;
using Moonglade.Utils;

namespace Moonglade.Features.Tag;

public record UpdateTagCommand(int Id, string? Name, Guid[]? PostIdsToUnlink = null) : ICommand<OperationCode>;

public class UpdateTagCommandHandler(
    BlogDbContext db,
    ILogger<UpdateTagCommandHandler> logger,
    IEventMediator eventMediator) : ICommandHandler<UpdateTagCommand, OperationCode>
{
    public async Task<OperationCode> HandleAsync(UpdateTagCommand request, CancellationToken ct)
    {
        var tag = await db.Tag.FindAsync([request.Id], ct);
        if (tag == null) return OperationCode.ObjectNotFound;

        if (request.Name is { } name)
        {
            tag.DisplayName = name;
            tag.NormalizedName = BlogTagHelper.NormalizeName(name, BlogTagHelper.TagNormalizationDictionary);
        }

        var changes = request.PostIdsToUnlink is { Length: > 0 } postIds
            ? await SaveWithUnlinksAsync(tag, postIds, request.Name is not null, ct)
            : await db.SaveChangesAsync(ct);
        if (changes > 0)
        {
            await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);
        }

        logger.LogInformation("Updated tag: {TagId}", request.Id);
        return OperationCode.Done;
    }

    private async Task<int> SaveWithUnlinksAsync(TagEntity tag, Guid[] postIds, bool rename, CancellationToken ct)
    {
        // Use one collection parameter for long lists on both providers.
        var links = db.PostTag.Where(link => link.TagId == tag.Id && EF.Parameter(postIds).Contains(link.PostId));
        var changes = await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            async token =>
            {
                var removed = await links.ExecuteDeleteAsync(token);
                return removed + await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            },
            async token =>
            {
                if (await links.AnyAsync(token)) return false;
                if (!rename) return true;

                var saved = await db.Tag.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tag.Id, token);
                return saved?.DisplayName == tag.DisplayName && saved?.NormalizedName == tag.NormalizedName;
            },
            ct);
        db.ChangeTracker.AcceptAllChanges();
        return changes;
    }
}
