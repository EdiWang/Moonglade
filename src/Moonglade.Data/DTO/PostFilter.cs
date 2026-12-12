namespace Moonglade.Data.DTO;

public record PostFilter(
    string Title = null,
    string ContentAbstract = null,
    string Tag = null,
    bool SortDescending = true,
    int? CategoryId = null,
    bool? Featured = null,
    bool? Outdated = null,
    DateTimeOffset? PublishedFrom = null,
    DateTimeOffset? PublishedBefore = null);
