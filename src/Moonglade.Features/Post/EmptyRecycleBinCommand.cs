using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace Moonglade.Features.Post;

public sealed class RecycleBinChangedException : Exception;

public record DeletedPostVersion(Guid Id, DateTime? DeletedAtUtc);

public record EmptyRecycleBinCommand(string ExpectedVersion = null) : ICommand<Guid[]>
{
    public static string Version(IEnumerable<DeletedPostVersion> posts)
    {
        var stamps = posts.OrderBy(p => p.Id).Select(p => $"{p.Id:N}:{p.DeletedAtUtc?.Ticks}");
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(",", stamps))));
    }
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
        var entries = await deleted.Select(p => new DeletedPostVersion(p.Id, p.DeletedAtUtc)).ToArrayAsync(ct);
        var guids = entries.Select(p => p.Id).ToArray();
        if (request.ExpectedVersion != null && request.ExpectedVersion != EmptyRecycleBinCommand.Version(entries))
            throw new RecycleBinChangedException();

        if (guids.Length == 0) return guids;

        // Limit SQL parameters and roll back the whole batch if a post was restored or added.
        await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            async token =>
            {
                var current = await deleted.Select(p => new DeletedPostVersion(p.Id, p.DeletedAtUtc)).ToArrayAsync(token);
                if (EmptyRecycleBinCommand.Version(current) != EmptyRecycleBinCommand.Version(entries))
                    throw new RecycleBinChangedException();

                foreach (var ids in guids.Chunk(500))
                {
                    var count = await deleted.Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync(token);
                    if (count != ids.Length) throw new RecycleBinChangedException();
                }

                if (await deleted.AnyAsync(token)) throw new RecycleBinChangedException();
            },
            async token => !await deleted.AnyAsync(token),
            System.Data.IsolationLevel.Serializable,
            ct);

        await eventMediator.PublishAsync(new PostChangedEvent(), cancellationToken: CancellationToken.None);

        logger.LogInformation("Recycle bin emptied.");

        return guids;
    }
}
