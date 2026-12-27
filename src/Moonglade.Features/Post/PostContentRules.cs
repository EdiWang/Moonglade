using System.Text.RegularExpressions;

namespace Moonglade.Features.Post;

public sealed class InvalidPostContentException(bool draft) : Exception
{
    public bool IsDraft { get; } = draft;
}

[Flags]
internal enum PublicationErrors
{
    None = 0,
    MissingTitle = 1,
    MissingSummary = 2,
    InvalidSlug = 4,
    EmptyBody = 8
}

internal static partial class PostContentRules
{
    public static PublicationErrors GetPublicationErrors(PostEntity post) =>
        GetPublicationErrors(post.Title, post.PostContent, post.ContentType, post.Slug, post.ContentAbstract);

    public static void RequirePublishable(PostEntity post)
    {
        if (GetPublicationErrors(post) != PublicationErrors.None) throw new InvalidPostContentException(false);
    }

    public static void Validate(string title, string body, string format, string slug, string summary, bool draft)
    {
        var valid = draft
            ? (!string.IsNullOrWhiteSpace(title) || HasBody(body, format)) && (slug.Length == 0 || ValidSlug().IsMatch(slug))
            : GetPublicationErrors(title, body, format, slug, summary) == PublicationErrors.None;
        if (!valid) throw new InvalidPostContentException(draft);
    }

    private static PublicationErrors GetPublicationErrors(string title, string body, string format, string slug, string summary)
    {
        var errors = PublicationErrors.None;
        if (string.IsNullOrWhiteSpace(title)) errors |= PublicationErrors.MissingTitle;
        if (string.IsNullOrWhiteSpace(summary)) errors |= PublicationErrors.MissingSummary;
        if (string.IsNullOrEmpty(slug) || !ValidSlug().IsMatch(slug)) errors |= PublicationErrors.InvalidSlug;
        if (!HasBody(body, format)) errors |= PublicationErrors.EmptyBody;
        return errors;
    }

    private static bool HasBody(string body, string format) =>
        !string.IsNullOrWhiteSpace(body) && (format == "markdown" || !EmptyHtml().IsMatch(body));

    internal const string SlugPattern = @"\A[a-z0-9][a-z0-9-]{0,127}\z";

    [GeneratedRegex(SlugPattern)]
    private static partial Regex ValidSlug();

    // Ignore empty editor blocks, but keep standalone media and other non-text content.
    [GeneratedRegex(@"\A(?:[\s\u200B\uFEFF]|&nbsp;|&#160;|</?(?:p|br|div|span|strong|em|h[1-6]|ul|ol|li|blockquote|pre|code)\b[^>]*>)*\z", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex EmptyHtml();
}
