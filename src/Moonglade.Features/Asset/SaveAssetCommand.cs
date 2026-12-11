using LiteBus.Commands.Abstractions;

namespace Moonglade.Features.Asset;

public sealed record SaveAssetCommand(Guid AssetId, string AssetBase64) : ICommand;

public class SaveAssetCommandHandler(BlogDbContext db) : ICommandHandler<SaveAssetCommand>
{
    public async Task HandleAsync(SaveAssetCommand request, CancellationToken ct)
    {
        if (request.AssetId == Guid.Empty) throw new ArgumentOutOfRangeException(nameof(request.AssetId));
        if (string.IsNullOrWhiteSpace(request.AssetBase64)) throw new ArgumentNullException(nameof(request.AssetBase64));

        var entity = await db.BlogAsset.FirstOrDefaultAsync(a => a.Id == request.AssetId, ct);

        if (entity == null)
        {
            db.BlogAsset.Add(new()
            {
                Id = request.AssetId,
                Base64Data = request.AssetBase64,
                LastModifiedTimeUtc = DateTime.UtcNow
            });
        }
        else
        {
            entity.Base64Data = request.AssetBase64;
            entity.LastModifiedTimeUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}
