using System.Text.RegularExpressions;

namespace Moonglade.Features.Post;

public sealed class InvalidPostContentException(bool draft) : Exception
{
    public bool IsDraft { get; } = draft;
}

internal static partial class PostContentRules
{
    public static bool CanPublish(PostEntity post) =>
        IsComplete(post.Title, post.PostContent, post.ContentType, post.Slug, post.ContentAbstract);

    public static void RequirePublishable(PostEntity post)
    {
        if (!CanPublish(post)) throw new InvalidPostContentException(false);
    }

    public static void Validate(string title, string body, string format, string slug, string summary, bool draft)
    {
        var valid = draft
            ? (!string.IsNullOrWhiteSpace(title) || HasBody(body, format)) && (slug.Length == 0 || ValidSlug().IsMatch(slug))
            : IsComplete(title, body, format, slug, summary);
        if (!valid) throw new InvalidPostContentException(draft);
    }

    private static bool IsComplete(string title, string body, string format, string slug, string summary) =>
        !string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(summary) &&
        !string.IsNullOrEmpty(slug) && ValidSlug().IsMatch(slug) && HasBody(body, format);

    private static bool HasBody(string body, string format) =>
        !string.IsNullOrWhiteSpace(body) && (format == "markdown" || !EmptyHtml().IsMatch(body));

    [GeneratedRegex(@"\A[a-z0-9\-]{1,128}\z")]
    private static partial Regex ValidSlug();

    // Ignore empty editor blocks, but keep standalone media and other non-text content.
    [GeneratedRegex(@"\A(?:[\s\u200B\uFEFF]|&nbsp;|&#160;|</?(?:p|br|div|span|strong|em|h[1-6]|ul|ol|li|blockquote|pre|code)\b[^>]*>)*\z", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex EmptyHtml();
}
