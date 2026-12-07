using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;

namespace Moonglade.Features.Tests.Post;

public partial class PublishScheduledPostCommandTests
{
    private static readonly DateTimeOffset DueCutoffUtc = new(2026, 8, 15, 1, 2, 3, TimeSpan.Zero);
    private static readonly DateTimeOffset SuccessfulPublishTimeUtc = DueCutoffUtc.AddSeconds(2);

    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    private static PostEntity CreatePostEntity(Guid id, PostStatus status, string slug, DateTime? scheduledPublishTimeUtc = null, DateTime? pubDateUtc = null)
    {
        return new PostEntity
        {
            Id = id,
            Title = "Test Post",
            Slug = slug,
            Author = "Author",
            PostContent = "Content",
            CommentEnabled = true,
            CreateTimeUtc = DateTime.UtcNow.AddDays(-1),
            LastModifiedUtc = DateTime.UtcNow.AddDays(-1),
            ContentAbstract = "Abstract",
            ContentLanguageCode = "en-us",
            IsFeedIncluded = true,
            PubDateUtc = pubDateUtc,
            ScheduledPublishTimeUtc = scheduledPublishTimeUtc,
            PostStatus = status,
            IsDeleted = false,
            RouteLink = pubDateUtc.HasValue ? $"{pubDateUtc:yyyy/M/d}/{slug}" : null,
            ContentType = "html"
        };
    }

    private sealed class SequenceTimeProvider(params DateTimeOffset[] utcTimes) : TimeProvider
    {
        private int _index;

        public override DateTimeOffset GetUtcNow()
        {
            var index = Math.Min(_index, utcTimes.Length - 1);
            _index++;
            return utcTimes[index];
        }
    }
}
