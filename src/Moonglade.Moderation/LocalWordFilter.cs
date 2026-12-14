using Edi.WordFilter;

namespace Moonglade.Moderation;

public class LocalWordFilter(string words)
{
    private readonly IMaskWordFilter _filter = new TrieTreeWordFilter(new StringWordSource(words ?? string.Empty));

    public string ModerateContent(string input) =>
        string.IsNullOrWhiteSpace(input) ? input : _filter.FilterContent(input);

    public bool HasBadWord(params string[] input) =>
        input?.Any(s => !string.IsNullOrWhiteSpace(s) && _filter.ContainsAnyWord(s)) == true;
}
