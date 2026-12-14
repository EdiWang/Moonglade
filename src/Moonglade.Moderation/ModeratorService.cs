namespace Moonglade.Moderation;

public interface IModeratorService
{
    (string Username, string Content) Mask(string username, string content, string keywords);
    bool Detect(string[] input, string keywords);
}

public class MoongladeModeratorService : IModeratorService
{
    public (string Username, string Content) Mask(string username, string content, string keywords)
    {
        var filter = new LocalWordFilter(keywords);
        return (filter.ModerateContent(username), filter.ModerateContent(content));
    }

    public bool Detect(string[] input, string keywords) => new LocalWordFilter(keywords).HasBadWord(input);
}
