using Moonglade.Data.DTO;
using Moonglade.Utils;

namespace Moonglade.Features.Post;

public static class PostQueryExtensions
{
    private static string PreviewText(string source, string format)
    {
        if (string.IsNullOrEmpty(source)) return null;
        var text = format == "markdown"
            ? ContentProcessor.MarkdownToContent(source, ContentProcessor.MarkdownConvertType.Text)
            : ContentProcessor.HtmlDecode(ContentProcessor.RemoveTags(source));
        text = text.Trim();
        if (text.Length <= 120) return text;
        var length = char.IsHighSurrogate(text[119]) ? 119 : 120;
        return text[..length] + "…";
    }

    public const int MaxPageIndex = 2_000;

    public static IQueryable<PostEntity> FilterByStatus(this IQueryable<PostEntity> query, PostStatus status) =>
        status switch
        {
            PostStatus.Draft => query.Where(p => p.PostStatus == PostStatus.Draft && !p.IsDeleted),
            PostStatus.Published => query.Where(p => p.PostStatus == PostStatus.Published && !p.IsDeleted),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };

    public static IQueryable<PostEntity> ScheduledDrafts(this IQueryable<PostEntity> query) =>
        query.FilterByStatus(PostStatus.Draft).Where(p => p.ScheduledPublishTimeUtc != null);

    public static IQueryable<PostSegment> SelectToSegment(this IQueryable<PostEntity> query, bool includeMetadata = false, bool draftPreview = false) =>
        query.Select(p => new PostSegment
        {
            Id = p.Id,
            Title = p.Title,
            DraftPreview = PreviewText(draftPreview && p.Title == "" && p.PostContent != null
                ? (p.PostContent.Length > 512 ? p.PostContent.Substring(0, 512) : p.PostContent)
                : null, p.ContentType),
            Slug = p.Slug,
            PubDateUtc = p.PubDateUtc,
            PostStatus = p.PostStatus,
            IsFeatured = p.IsFeatured,
            IsDeleted = p.IsDeleted,
            DeletedAtUtc = p.DeletedAtUtc,
            DeletedByAccountId = p.DeletedByAccountId,
            IsOutdated = p.IsOutdated,
            CreateTimeUtc = p.CreateTimeUtc,
            LastModifiedUtc = p.LastModifiedUtc,
            ScheduledPublishTimeUtc = p.ScheduledPublishTimeUtc,
            ContentAbstract = p.ContentAbstract,
            Categories = includeMetadata
                ? p.PostCategory.OrderBy(pc => pc.Category.DisplayName).Select(pc => pc.Category.DisplayName).ToList()
                : null,
            Tags = includeMetadata
                ? p.Tags.OrderBy(t => t.DisplayName).Select(t => t.DisplayName).ToList()
                : null
        });

    public static IQueryable<PostDigest> SelectToDigest(this IQueryable<PostEntity> query) =>
        query.Select(p => new PostDigest
        {
            Title = p.Title,
            Slug = p.Slug,
            ContentAbstract = p.ContentAbstract,
            PubDateUtc = p.PubDateUtc.GetValueOrDefault(),
            LangCode = p.ContentLanguageCode,
            IsFeatured = p.IsFeatured,
            Tags = p.Tags.Select(pt => new Moonglade.Data.DTO.Tag
            {
                NormalizedName = pt.NormalizedName,
                DisplayName = pt.DisplayName
            })
        });
}
