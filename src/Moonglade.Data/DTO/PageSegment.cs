namespace Moonglade.Data.DTO;

public record PageSegment
{
    public Guid Id { get; set; }

    public string Title { get; set; }

    public string MetaDescription { get; set; }

    public bool HideSidebar { get; set; }

    public IReadOnlyList<string> MenuPaths { get; set; } = [];

    public string Slug { get; set; }

    public bool IsPublished { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAtUtc { get; set; }

    public Guid? DeletedByAccountId { get; set; }

    public string DeletedByName { get; set; }

    public DateTime CreateTimeUtc { get; set; }

    public DateTime? UpdateTimeUtc { get; set; }
}