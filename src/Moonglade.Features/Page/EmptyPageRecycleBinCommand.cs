using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;

namespace Moonglade.Features.Page;

public record EmptyPageRecycleBinCommand : ICommand<string[]>;

public class EmptyPageRecycleBinCommandHandler(
    BlogDbContext db,
    IEventMediator events,
    ILogger<EmptyPageRecycleBinCommandHandler> logger) : ICommandHandler<EmptyPageRecycleBinCommand, string[]>
{
    public async Task<string[]> HandleAsync(EmptyPageRecycleBinCommand request, CancellationToken ct)
    {
        var deletedPages = await db.BlogPage
            .Where(p => p.IsDeleted)
            .ToArrayAsync(ct);

        if (deletedPages.Length == 0) return [];

        var styleSheetIds = new HashSet<Guid>();
        foreach (var page in deletedPages)
        {
            if (Guid.TryParse(page.CssId, out var id)) styleSheetIds.Add(id);
        }

        if (styleSheetIds.Count > 0)
        {
            var styleSheets = await db.StyleSheet.Where(css => styleSheetIds.Contains(css.Id)).ToListAsync(ct);
            db.StyleSheet.RemoveRange(styleSheets);
        }

        db.BlogPage.RemoveRange(deletedPages);
        if (await db.SaveChangesAsync(ct) > 0)
        {
            await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        }

        logger.LogInformation("Page recycle bin emptied.");

        return deletedPages.Select(p => p.Slug).ToArray();
    }
}
