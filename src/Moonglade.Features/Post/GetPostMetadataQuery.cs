using LiteBus.Queries.Abstractions;

namespace Moonglade.Features.Post;

public record PostMetadata(Guid Id, string Title, int[] CategoryIds, string[] Tags, bool Featured, bool Outdated);

public record GetPostMetadataQuery(Guid Id) : IQuery<PostMetadata>;

public class GetPostMetadataQueryHandler(BlogDbContext db) : IQueryHandler<GetPostMetadataQuery, PostMetadata>
{
    public Task<PostMetadata> HandleAsync(GetPostMetadataQuery request, CancellationToken ct) =>
        db.Post.FilterByStatus(PostStatus.Published)
            .Where(p => p.Id == request.Id)
            .AsSplitQuery()
            .Select(p => new PostMetadata(
                p.Id, p.Title,
                p.PostCategory.Select(pc => pc.CategoryId).ToArray(),
                p.Tags.OrderBy(t => t.DisplayName).Select(t => t.DisplayName).ToArray(),
                p.IsFeatured, p.IsOutdated))
            .SingleOrDefaultAsync(ct);
}
