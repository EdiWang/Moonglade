using Moonglade.Data.DTO;

namespace Moonglade.Features.Tag;

internal static class TagQueryExtensions
{
    private static IQueryable<PostTagEntity> PublicPostTags(this BlogDbContext db) =>
        db.PostTag.Where(pt => pt.Post.PostStatus == PostStatus.Published && !pt.Post.IsDeleted);

    public static IQueryable<TagEntity> PublicTags(this BlogDbContext db)
    {
        var links = db.PublicPostTags();
        return db.Tag.AsNoTracking().Where(t => links.Any(pt => pt.TagId == t.Id));
    }

    public static IQueryable<TagWithCount> PublicTagCounts(this BlogDbContext db) =>
        db.PublicPostTags()
            .GroupBy(pt => pt.Tag)
            .Select(g => new TagWithCount
            {
                Id = g.Key.Id,
                DisplayName = g.Key.DisplayName,
                NormalizedName = g.Key.NormalizedName,
                PostCount = g.Count()
            });
}
