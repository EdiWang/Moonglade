namespace Moonglade.Features.Page;

public static class PageQueryExtensions
{
    public static IQueryable<PageEntity> PublishedPages(this IQueryable<PageEntity> pages) =>
        pages.Where(page => page.IsPublished && !page.IsDeleted);
}
