using LiteBus.Queries.Abstractions;
using Moonglade.Data.DTO;

namespace Moonglade.Features.Page;

public record ListPageSegmentsQuery(bool IncludeDeleted = false, bool DeletedOnly = false) : IQuery<List<PageSegment>>;

public class ListPageSegmentsQueryHandler(BlogDbContext db) : IQueryHandler<ListPageSegmentsQuery, List<PageSegment>>
{
    public Task<List<PageSegment>> HandleAsync(ListPageSegmentsQuery request, CancellationToken ct) =>
        db.BlogPage.AsNoTracking()
            .Where(page => request.IncludeDeleted || page.IsDeleted == request.DeletedOnly)
            .Select(page => new PageSegment
            {
                Id = page.Id,
                MetaDescription = page.MetaDescription,
                HideSidebar = page.HideSidebar,
                CreateTimeUtc = page.CreateTimeUtc,
                UpdateTimeUtc = page.UpdateTimeUtc,
                DeletedAtUtc = page.DeletedAtUtc,
                DeletedByAccountId = page.DeletedByAccountId,
                DeletedByName = page.DeletedByAccountId == null ? null : db.BlogAccount
                    .Where(account => account.Id == page.DeletedByAccountId)
                    .Select(account => account.DisplayName).FirstOrDefault(),
                Slug = page.Slug,
                Title = page.Title,
                IsPublished = page.IsPublished,
                IsDeleted = page.IsDeleted
            })
            .ToListAsync(ct);
}