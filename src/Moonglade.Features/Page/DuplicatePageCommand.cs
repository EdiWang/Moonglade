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

        copy.Slug = await PageSlug.ForCopyAsync(db, copy.Slug, ct);

        await PageStyleSheet.ApplyAsync(db, copy, style?.CssContent, now, ct);
        db.BlogPage.Add(copy);
        await PageSlug.SaveAsync(db, copy, ct);
        await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        return copy;
    }
}
