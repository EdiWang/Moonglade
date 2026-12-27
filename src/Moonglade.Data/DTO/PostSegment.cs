using System.Text.Json.Serialization;

namespace Moonglade.Data.DTO;

public record PostSegment
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> Categories { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> Tags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DraftPreview { get; init; }

    public Guid Id { get; init; }
    public string Title { get; init; }
    public string Slug { get; init; }
    public string ContentAbstract { get; init; }
    public DateTime? PubDateUtc { get; init; }
    public DateTime CreateTimeUtc { get; init; }
    public DateTime? LastModifiedUtc { get; init; }
    public DateTime? ScheduledPublishTimeUtc { get; init; }
    public PostStatus PostStatus { get; init; }
    public bool IsFeatured { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DeletedAtUtc { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DeletedByAccountId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DeletedByName { get; init; }

    public bool IsDeleted { get; init; }
    public bool IsOutdated { get; init; }
}
