using LiteBus.Queries.Abstractions;
using Moonglade.Utils;
using System.Text.RegularExpressions;

namespace Moonglade.Features.Post;

public record DraftWordCountsQuery(Guid[] Ids) : IQuery<Dictionary<Guid, int>>;

public class DraftWordCountsQueryHandler(BlogDbContext db) : IQueryHandler<DraftWordCountsQuery, Dictionary<Guid, int>>
{
    public async Task<Dictionary<Guid, int>> HandleAsync(DraftWordCountsQuery request, CancellationToken ct)
    {
        var drafts = db.Post.AsNoTracking().FilterByStatus(PostStatus.Draft)
            .Where(p => request.Ids.Contains(p.Id))
            .Select(p => new ValueTuple<Guid, string, string>(p.Id, p.PostContent, p.ContentType));

        var counts = new Dictionary<Guid, int>();
        await foreach (var (id, content, type) in drafts.AsAsyncEnumerable().WithCancellation(ct))
        {
            counts[id] = CountWords(content, type);
        }
        return counts;
    }

    private static readonly Regex Markup = new(
        """<!--.*?-->|<(?<close>/?)(?<name>[a-zA-Z][\w:-]*)(?:[^<>"']|"[^"]*"|'[^']*')*>""",
        RegexOptions.Singleline | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static int CountWords(string content, string type)
    {
        if (string.IsNullOrWhiteSpace(content)) return 0;
        var html = type == "markdown" ? ContentProcessor.MarkdownToPostHtml(content) : content;
        var text = new StringBuilder();
        var start = 0;
        string excluded = null;
        foreach (Match tag in Markup.Matches(html))
        {
            var name = tag.Groups["name"].Value.ToLowerInvariant();
            if (excluded == null)
            {
                text.Append(html, start, tag.Index - start);
                if (name is "pre" or "code" or "script" or "style" or "template")
                {
                    if (tag.Groups["close"].Length == 0) excluded = name;
                }
                if (name is not ("span" or "a" or "strong" or "em" or "b" or "i" or "u" or "s" or "mark"))
                    text.Append(' ');
            }
            else if (name == excluded && tag.Groups["close"].Length != 0)
            {
                excluded = null;
            }
            start = tag.Index + tag.Length;
        }
        if (excluded == null) text.Append(html, start, html.Length - start);

        var count = 0;
        var inWord = false;
        foreach (var rune in ContentProcessor.HtmlDecode(text.ToString()).EnumerateRunes())
        {
            if (rune.Value is >= 0x3400 and <= 0x9FFF or >= 0x20000 and <= 0x323AF or
                >= 0xF900 and <= 0xFAFF or >= 0x3041 and <= 0x3096 or >= 0x30A1 and <= 0x30FA)
            {
                count++;
                inWord = false;
            }
            else if (Rune.IsLetterOrDigit(rune))
            {
                if (!inWord) count++;
                inWord = true;
            }
            else if (rune.Value is not (0x27 or 0x2019) && Rune.GetUnicodeCategory(rune) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                inWord = false;
            }
        }
        return count;
    }
}
