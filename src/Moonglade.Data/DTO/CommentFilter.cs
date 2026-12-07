namespace Moonglade.Data.DTO;

public record CommentFilter(
    string Username = null,
    string Email = null,
    string CommentContent = null,
    DateTime? StartTimeUtc = null,
    DateTime? EndTimeUtc = null,
    string SortBy = null,
    bool SortDescending = true)
{
    public bool Inbox { get; init; }
    public string Search { get; init; }
    public Guid? PostId { get; init; }
    public bool? IsApproved { get; init; }

    public bool UseInbox => Inbox || !string.IsNullOrWhiteSpace(Search) || PostId.HasValue || IsApproved.HasValue;
}
