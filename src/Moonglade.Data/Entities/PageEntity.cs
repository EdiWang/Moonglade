namespace Moonglade.Data.Entities;

public class PageEntity
{
    public const int TitleMaxLength = 128;
    public const int SlugMaxLength = 128;
    public const int DescriptionMaxLength = 256;

    public Guid Id { get; set; }
    public string Title { get; set; }
    public string Slug { get; set; }
    public string MetaDescription { get; set; }
    public string HtmlContent { get; set; }
    public string CssId { get; set; }
    public bool HideSidebar { get; set; }
    public bool IsPublished { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByAccountId { get; set; }
    public DateTime CreateTimeUtc { get; set; }
    public DateTime? UpdateTimeUtc { get; set; }
}