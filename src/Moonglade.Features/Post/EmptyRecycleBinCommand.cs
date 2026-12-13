using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace Moonglade.Features.Post;

public sealed class RecycleBinChangedException : Exception;

public record EmptyRecycleBinCommand(string ExpectedVersion = null) : ICommand<Guid[]>
{
    public static string Version(IEnumerable<Guid> ids) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(",", ids.Order()))));
}

public class EmptyRecycleBinCommandHandler(
    BlogDbContext db,
    ILogger<EmptyRecycleBinCommandHandler> logger,
    IEventMediator eventMediator
    ) : ICommandHandler<EmptyRecycleBinCommand, Guid[]>
{
    public async Task<Guid[]> HandleAsync(EmptyRecycleBinCommand request, CancellationToken ct)
    {
        var deleted = db.Post.Where(p => p.IsDeleted);
        var guids = await deleted.Select(p => p.Id).ToArrayAsync(ct);
        if (request.ExpectedVersion != null && request.ExpectedVersion != EmptyRecycleBinCommand.Version(guids))
            throw new RecycleBinChangedException();

        if (guids.Length == 0) return guids;

        // Limit SQL parameters and roll back the whole batch if a post was restored or added.
        await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            async token =>
            {
                foreach (var ids in guids.Chunk(500))
                {
                    var count = await deleted.Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync(token);
                    if (count != ids.Length) throw new RecycleBinChangedException();
                }

                if (await deleted.AnyAsync(token)) throw new RecycleBinChangedException();
            },
            async token => !await deleted.AnyAsync(token),
            ct);

        await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);

        logger.LogInformation("Recycle bin emptied.");

        return guids;
    }
}
