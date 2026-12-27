using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Page;

public record GetStyleSheetQuery(Guid Id, Guid? EditorPageId = null) : IQuery<StyleSheetEntity>;

public class GetStyleSheetQueryHandler(BlogDbContext db) : IQueryHandler<GetStyleSheetQuery, StyleSheetEntity>
{
    public Task<StyleSheetEntity> HandleAsync(GetStyleSheetQuery request, CancellationToken cancellationToken)
    {
        var pages = request.EditorPageId is Guid pageId
            ? db.BlogPage.Where(p => p.Id == pageId && !p.IsDeleted)
            : db.BlogPage.PublishedPages();
        var cssId = request.Id.ToString();

        return db.StyleSheet.AsNoTracking().SingleOrDefaultAsync(
            s => s.Id == request.Id && pages.Any(p => p.CssId != null && p.CssId.ToLower() == cssId),
            cancellationToken);
    }
}