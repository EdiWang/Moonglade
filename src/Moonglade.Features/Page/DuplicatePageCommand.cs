using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;

namespace Moonglade.Features.Page;

public record DuplicatePageCommand(Guid Id) : ICommand<PageEntity>;

public class DuplicatePageCommandHandler(BlogDbContext db, IEventMediator events) : ICommandHandler<DuplicatePageCommand, PageEntity>
{
    public async Task<PageEntity> HandleAsync(DuplicatePageCommand request, CancellationToken ct)
    {
        var copy = await db.BlogPage.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == request.Id && !p.IsDeleted, ct);
        if (copy is null) return null;

        var style = await PageStyleSheet.FindAsync(db, copy.CssId, ct);
        var now = DateTime.UtcNow;
        copy.Id = Guid.NewGuid();
        copy.IsPublished = false;
        copy.CreateTimeUtc = now;
        copy.UpdateTimeUtc = now;
        copy.CssId = string.Empty;

        const int maxStemLength = 128 - 6 - 12; // Reserve "-copy-" and the random suffix.
        var stem = copy.Slug[..Math.Min(copy.Slug.Length, maxStemLength)].Trim('-');
        if (stem.Length == 0) stem = "page";
        do
        {
            copy.Slug = $"{stem}-copy-{Guid.NewGuid().ToString("N")[..12]}";
        } while (await db.BlogPage.AnyAsync(p => p.Slug == copy.Slug, ct));

        await PageStyleSheet.ApplyAsync(db, copy, style?.CssContent, now, ct);
        db.BlogPage.Add(copy);
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        return copy;
    }
}
