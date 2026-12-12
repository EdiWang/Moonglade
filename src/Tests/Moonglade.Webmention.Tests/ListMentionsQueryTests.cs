using Moonglade.Data;
using Moonglade.Data.Entities;

namespace Moonglade.Webmention.Tests;

public class ListMentionsQueryTests
{
    private static readonly Guid Post = Guid.NewGuid();
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<BlogDbContext> CreateDatabaseAsync(CancellationToken ct)
    {
        var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Mention.AddRange(
            Mention(Post, "example.org", "Old title", 1),
            Mention(Post, "blog.example.org", "Cloud", 2),
            Mention(Post, "example.org", "Cloud", 3),
            Mention(Guid.NewGuid(), "example.org", "Cloud", 4));
        await db.SaveChangesAsync(ct);
        return db;
    }

    private static MentionEntity Mention(Guid post, string domain, string title, int day) => new()
    {
        Id = Guid.NewGuid(),
        TargetPostId = post,
        TargetPostTitle = title,
        Domain = domain,
        SourceUrl = $"https://{domain}/{day}",
        SourceTitle = "News &#8211; " + day,
        SourceIp = "192.0.2.1",
        PingTimeUtc = Start.AddDays(day)
    };

    [Fact]
    public async Task ByPost_GroupsRenamesByIdAndCountsAcrossPages()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await CreateDatabaseAsync(ct);
        var criteria = new ListMentionsQuery(PageSize: 1);
        var (items, total) = await new ListMentionGroupsQueryHandler(db).HandleAsync(new(criteria, true, true), ct);

        Assert.Equal(2, total);
        var group = Assert.Single(items);
        Assert.Equal(Post, group.PostId);
        Assert.Equal("Cloud", group.Name);
        Assert.Equal(3, group.Count);
        Assert.Equal(2, group.RelatedCount);
        Assert.Equal(Start.AddDays(3), group.LatestUtc);
    }

    [Fact]
    public async Task ByWebsite_FiltersBeforeCountingAndDrillsIntoExactDomain()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await CreateDatabaseAsync(ct);
        var criteria = new ListMentionsQuery(Search: "CLOUD", StartTimeUtc: Start.AddDays(2));
        var (items, total) = await new ListMentionGroupsQueryHandler(db).HandleAsync(new(criteria, false, false), ct);

        Assert.Equal(2, total);
        Assert.Equal("example.org", items[0].Name);
        Assert.Equal(2, items[0].Count);
        Assert.Equal(2, items[0].RelatedCount);

        var (rows, count) = await new ListMentionsQueryHandler(db).HandleAsync(
            criteria with { Website = items[0].Name, PostId = Post }, ct);
        Assert.Equal(1, count);
        var row = Assert.Single(rows);
        Assert.Equal("News – 3", row.DisplayTitle);
        Assert.Null(row.PublicRoute);
    }
}
