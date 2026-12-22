using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;

namespace Moonglade.Features.Tests.Post;

public class PostViewCommandTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 0, 15, 0, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedClock(Now);
    private static readonly DateOnly TodayUtc = DateOnly.FromDateTime(Now.UtcDateTime);

    [Fact]
    public async Task RequestAndViewCounts_SerializeFirstWriteAndPreserveAllConcurrentIncrements()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = CreateOptions();
        await using var anchor = new BlogDbContext(options);
        await anchor.Database.OpenConnectionAsync(ct);
        await anchor.Database.EnsureCreatedAsync(ct);
        var postId = await SeedPostAsync(anchor, PostStatus.Published, false, ct);
        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequestOptions = new DbContextOptionsBuilder<BlogDbContext>(options)
            .AddInterceptors(new SaveProbe(async token =>
            {
                saving.SetResult();
                await resume.Task.WaitAsync(token);
            }))
            .Options;
        await using var firstDb = new BlogDbContext(firstRequestOptions);
        var firstRequest = RequestHandler(firstDb).HandleAsync(new AddRequestCountCommand(postId), ct);
        await Task.WhenAny(saving.Task, firstRequest).WaitAsync(ct);
        Assert.True(saving.Task.IsCompletedSuccessfully);

        await using var firstViewDb = new BlogDbContext(options);
        var firstView = ViewHandler(firstViewDb).HandleAsync(new AddViewCountCommand(postId), ct);
        var viewCompletedBeforeRequest = firstView.IsCompleted;
        resume.SetResult();

        var firstCounts = await Task.WhenAll(firstRequest, firstView);
        Assert.Equal([1, 1], firstCounts);
        Assert.False(viewCompletedBeforeRequest);

        const int concurrentWrites = 24;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, concurrentWrites).Select(async _ =>
        {
            await start.Task;
            await using var db = new BlogDbContext(options);
            return await RequestHandler(db, new FixedClock(Now.AddMinutes(15)))
                .HandleAsync(new AddRequestCountCommand(postId), ct);
        }).ToArray();
        var views = Enumerable.Range(0, concurrentWrites).Select(async _ =>
        {
            await start.Task;
            await using var db = new BlogDbContext(options);
            return await ViewHandler(db).HandleAsync(new AddViewCountCommand(postId), ct);
        }).ToArray();

        start.SetResult();
        await Task.WhenAll(requests.Concat(views));
        Assert.Equal(Enumerable.Range(2, concurrentWrites), (await Task.WhenAll(requests)).Order());
        Assert.Equal(Enumerable.Range(2, concurrentWrites), (await Task.WhenAll(views)).Order());

        var counter = await anchor.PostView.SingleAsync(ct);
        Assert.Equal((concurrentWrites + 1, concurrentWrites + 1), (counter.RequestCount, counter.ViewCount));
        Assert.Equal(Now.UtcDateTime, counter.BeginTimeUtc);
        var daily = await anchor.PostViewDaily.SingleAsync(ct);
        Assert.Equal((postId, TodayUtc, concurrentWrites + 1), (daily.PostId, daily.ViewDateUtc, daily.ViewCount));
    }

    [Fact]
    public async Task ViewCount_WhenDailyInsertFailsRollsBackTotalAndReleasesLock()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = CreateOptions();
        await using var anchor = new BlogDbContext(options);
        await anchor.Database.OpenConnectionAsync(ct);
        await anchor.Database.EnsureCreatedAsync(ct);
        var postId = await SeedPostAsync(anchor, PostStatus.Published, false, ct);
        await RequestHandler(anchor).HandleAsync(new AddRequestCountCommand(postId), ct);
        anchor.ChangeTracker.Clear();

        var writeOptions = new DbContextOptionsBuilder<BlogDbContext>(options)
            .AddInterceptors(new SaveProbe(async token =>
            {
                await using var writer = new BlogDbContext(options);
                writer.PostViewDaily.Add(new PostViewDailyEntity { PostId = postId, ViewDateUtc = TodayUtc, ViewCount = 1 });
                await writer.SaveChangesAsync(token);
            }))
            .Options;
        await using var db = new BlogDbContext(writeOptions);
        Assert.Equal(-1, await ViewHandler(db).HandleAsync(new AddViewCountCommand(postId), ct));
        Assert.Equal(0, (await anchor.PostView.AsNoTracking().SingleAsync(ct)).ViewCount);
        Assert.Equal(1, (await anchor.PostViewDaily.AsNoTracking().SingleAsync(ct)).ViewCount);

        Assert.Equal(1, await ViewHandler(anchor).HandleAsync(new AddViewCountCommand(postId), ct));
        Assert.Equal(2, (await anchor.PostViewDaily.SingleAsync(ct)).ViewCount);
    }

    [Theory]
    [InlineData(PostStatus.Draft, false)]
    [InlineData(PostStatus.Published, true)]
    public async Task ViewCount_HiddenPostLeavesTotalAndDailyCountsUnchanged(PostStatus status, bool deleted)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new BlogDbContext(CreateOptions());
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        var postId = await SeedPostAsync(db, status, deleted, ct);
        await SeedPostAsync(db, PostStatus.Published, false, ct);
        await RequestHandler(db).HandleAsync(new AddRequestCountCommand(postId), ct);
        var command = new AddViewCountCommand(postId);

        Assert.Equal(0, await ViewHandler(db).HandleAsync(command, ct));
        Assert.Empty(await db.PostViewDaily.ToListAsync(ct));
        var counter = await db.PostView.SingleAsync(ct);
        Assert.Equal(0, counter.ViewCount);

        counter.ViewCount = 7;
        db.PostViewDaily.Add(new PostViewDailyEntity { PostId = postId, ViewDateUtc = TodayUtc, ViewCount = 2 });
        await db.SaveChangesAsync(ct);

        Assert.Equal(0, await ViewHandler(db).HandleAsync(command, ct));
        Assert.Equal(7, (await db.PostView.AsNoTracking().SingleAsync(ct)).ViewCount);
        Assert.Equal(2, (await db.PostViewDaily.AsNoTracking().SingleAsync(ct)).ViewCount);
    }

    [Fact]
    public async Task ViewCount_WithoutRequestRowReturnsZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = CreateOptions();
        await using var db = new BlogDbContext(options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);

        var postId = await SeedPostAsync(db, PostStatus.Published, false, ct);
        Assert.Equal(0, await ViewHandler(db).HandleAsync(new AddViewCountCommand(postId), ct));
        Assert.Empty(await db.PostViewDaily.ToListAsync(ct));
    }

    private static async Task<Guid> SeedPostAsync(BlogDbContext db, PostStatus status, bool deleted, CancellationToken ct)
    {
        var post = new PostEntity
        {
            Id = Guid.NewGuid(),
            Title = "Test post",
            Slug = $"test-post-{Guid.NewGuid():N}",
            Author = "Author",
            PostContent = "Content",
            ContentType = "html",
            CreateTimeUtc = Now.UtcDateTime,
            PubDateUtc = status == PostStatus.Published ? Now.UtcDateTime : null,
            PostStatus = status,
            IsDeleted = deleted
        };
        db.Post.Add(post);
        await db.SaveChangesAsync(ct);
        return post.Id;
    }

    private static AddRequestCountCommandHandler RequestHandler(BlogDbContext db, TimeProvider? clock = null) =>
        new(db, clock ?? Clock, NullLogger<AddRequestCountCommandHandler>.Instance);

    private static AddViewCountCommandHandler ViewHandler(BlogDbContext db) =>
        new(db, Clock, NullLogger<AddViewCountCommandHandler>.Instance);

    private static DbContextOptions<BlogDbContext> CreateOptions() =>
        new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source=post-view-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False")
            .Options;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class SaveProbe(Func<CancellationToken, Task> beforeSave) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await beforeSave(cancellationToken);
            return result;
        }
    }
}
