using LiteBus.Events.Abstractions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Post;
using Moq;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Features.Tests.Post;

public class CreatePostCommandTests
{
    [Fact]
    public void PostContract_UsesOnlyDraftAndPublishedAndDefaultsToSave()
    {
        Assert.Equal([PostStatus.Draft, PostStatus.Published], Enum.GetValues<PostStatus>());
        Assert.Equal(1, (int)PostStatus.Draft);
        Assert.Equal(3, (int)PostStatus.Published);
        Assert.Equal(PostStatus.Draft, new PostEntity().PostStatus);
        Assert.Equal(PostSaveAction.Save, new PostEditModel().Action);
    }

    [Fact]
    public async Task HandleAsync_ScheduleWithoutSummary_RejectsCreation()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        model.Abstract = " ";

        var error = await Assert.ThrowsAsync<InvalidPostContentException>(() =>
            CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct));

        Assert.False(error.IsDraft);
        Assert.Empty(await db.Post.ToListAsync(ct));
    }

    [Fact]
    public async Task HandleAsync_PastSchedule_RejectsCreation()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(-1);
        await Assert.ThrowsAsync<InvalidScheduleTimeException>(() =>
            CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct));
        Assert.Empty(await db.Post.ToListAsync(ct));
    }

    [Theory]
    [InlineData("Title", null)]
    [InlineData(null, "<p>Body</p>")]
    [InlineData("", "<img src='photo.png'>")]
    public async Task OrdinaryDraft_SavesEitherTitleOrBody(string? title, string? body)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Title = title!;
        model.EditorContent = body!;
        model.ContentType = "html";
        model.Slug = model.Abstract = null!;
        await CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct);

        var post = await db.Post.SingleAsync(ct);
        Assert.Equal(title ?? "", post.Title);
        Assert.Equal(body ?? "", post.PostContent);
        Assert.Empty(post.ContentAbstract);
        Assert.Empty(post.Slug);
        var list = await new ListPostSegmentByStatusQueryHandler(db)
            .HandleAsync(new ListPostSegmentByStatusQuery(PostListKind.Draft), ct);
        if (title is null) Assert.Equal("Body", Assert.Single(list).DraftPreview);

        await Assert.ThrowsAsync<InvalidPostContentException>(() =>
            new PublishPostCommandHandler(db, Mock.Of<ILogger<PublishPostCommandHandler>>(), Mock.Of<IEventMediator>())
                .HandleAsync(new PublishPostCommand(post.Id), ct));
        await Assert.ThrowsAsync<InvalidPostContentException>(() =>
            new ChangeScheduleCommandHandler(db, Mock.Of<IEventMediator>(), TimeProvider.System, Mock.Of<ILogger<ChangeScheduleCommandHandler>>())
                .HandleAsync(new ChangeScheduleCommand(post.Id, ScheduleAction.Schedule, null, post.LastModifiedUtc, DateTime.UtcNow.AddDays(1)), ct));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("-post", false)]
    [InlineData("-", false)]
    [InlineData("", true)]
    [InlineData("a", true)]
    [InlineData("1-post", true)]
    public void PostEditModel_ValidatesSlugPrefix(string slug, bool valid)
    {
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Slug = slug;
        var context = new ValidationContext(model) { MemberName = nameof(PostEditModel.Slug) };
        Assert.Equal(valid, Validator.TryValidateProperty(model.Slug, context, null));
    }

    [Fact]
    public async Task Draft_AllowsEmptySlug()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Slug = "";
        await CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct);

        var saved = await db.Post.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PostStatus.Draft, saved.PostStatus);
        Assert.Equal("", saved.Slug);
    }

    [Theory]
    [InlineData(PostSaveAction.Save, "Title", "Body", "-post")]
    [InlineData(PostSaveAction.Publish, "Title", "Body", "-post")]
    [InlineData(PostSaveAction.Schedule, "Title", "Body", "-post")]
    [InlineData(PostSaveAction.Save, " ", "<p><br></p>", "")]
    [InlineData(PostSaveAction.Save, "", "<p>&nbsp;</p>", "")]
    [InlineData(PostSaveAction.Save, "Title", "", "bad slug")]
    [InlineData(PostSaveAction.Schedule, "Title", "Body", "")]
    [InlineData(PostSaveAction.Publish, "Title", "", "slug")]
    public async Task InvalidContent_RejectsCreation(PostSaveAction action, string title, string body, string slug)
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = action;
        model.Title = title;
        model.EditorContent = body;
        model.ContentType = "html";
        model.Slug = slug;
        model.ScheduledPublishTimeUtc = DateTime.UtcNow.AddDays(1);
        await Assert.ThrowsAsync<InvalidPostContentException>(() =>
            CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct));
        Assert.Empty(await db.Post.ToListAsync(ct));
    }

    private static BlogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BlogDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_CacheNotificationFails_ReturnsCommittedPost()
    {
        using var db = CreateDbContext();
        var events = new Mock<IEventMediator>();
        events.Setup(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), default, CancellationToken.None))
            .ThrowsAsync(new InvalidOperationException("Cache unavailable"));
        var handler = new CreatePostCommandHandler(db, Mock.Of<ILogger<CreatePostCommandHandler>>(), events.Object);
        var ct = TestContext.Current.CancellationToken;

        var saved = await handler.HandleAsync(new CreatePostCommand(CreatePostEditModel(PostStatus.Draft)), ct);

        Assert.Equal(saved.Id, (await db.Post.AsNoTracking().SingleAsync(ct)).Id);
        events.Verify(m => m.PublishAsync(It.IsAny<PostChangedEvent>(), default, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_DraftPost_DoesNotSetPublishDateOrRouteLink()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);

        var result = await handler.HandleAsync(new CreatePostCommand(CreatePostEditModel(PostStatus.Draft)), TestContext.Current.CancellationToken);

        Assert.Null(result.PubDateUtc);
        Assert.Null(result.RouteLink);
        Assert.False(result.IsFirstPublication);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.Equal(post.LastModifiedUtc, result.LastModifiedUtc);
        Assert.Equal(0, Assert.IsType<DateTime>(result.LastModifiedUtc).Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Null(post.PubDateUtc);
        Assert.Null(post.RouteLink);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task HandleAsync_PublishedPost_SetsPublishDateAndRouteLink()
    {
        using var db = CreateDbContext();
        var events = new Mock<IEventMediator>();
        var handler = new CreatePostCommandHandler(db, Mock.Of<ILogger<CreatePostCommandHandler>>(), events.Object);
        var before = DateTime.UtcNow;

        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Publish;
        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        var after = DateTime.UtcNow;
        var publishDate = result.PubDateUtc;
        Assert.True(result.IsFirstPublication);
        Assert.Null(result.PreviousModifiedUtc);
        Assert.IsType<PostChangedEvent>(Assert.Single(events.Invocations).Arguments[0]);
        Assert.NotNull(publishDate);
        Assert.InRange(publishDate.Value, before, after);
        Assert.Equal(FormattableString.Invariant($"{publishDate:yyyy/M/d}/test-post"), result.RouteLink);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Published, post.PostStatus);
        Assert.Equal(result.PubDateUtc, post.PubDateUtc);
        Assert.Equal(result.RouteLink, post.RouteLink);
        Assert.Null(post.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task HandleAsync_ScheduledPost_SetsScheduledTimeAndDoesNotGenerateRouteLink()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var scheduledTime = DateTime.UtcNow.AddHours(2);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Schedule;
        model.ScheduledPublishTimeUtc = scheduledTime;

        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        Assert.Null(result.PubDateUtc);
        Assert.Null(result.RouteLink);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.Equal(PostStatus.Draft, post.PostStatus);
        Assert.Null(post.PubDateUtc);
        Assert.Null(post.RouteLink);
        Assert.Equal(scheduledTime, post.ScheduledPublishTimeUtc);
    }

    [Fact]
    public async Task HandleAsync_NormalizesTextFields()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Title = "  Test Title  ";
        model.Slug = "  Mixed-Case-Slug  ";
        model.Author = "  Author Name  ";
        model.Abstract = "  Abstract Text  ";

        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.Equal("Test Title", post.Title);
        Assert.Equal("mixed-case-slug", post.Slug);
        Assert.Equal("Author Name", post.Author);
        Assert.Equal("Abstract Text", post.ContentAbstract);
    }

    [Fact]
    public async Task HandleAsync_WithAiAssistedContent_PersistsDisclosure()
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.ContainsAiAssistedContent = true;

        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.True(post.ContainsAiAssistedContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_PublishedSlugConflict_AppendsSuffixToSlug(bool recycled)
    {
        using var db = CreateDbContext();
        var existingPublishDate = DateTime.UtcNow;
        var owner = CreatePostEntity(Guid.NewGuid(), PostStatus.Published, "test-post", existingPublishDate);
        owner.IsDeleted = recycled;
        db.Post.Add(owner);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = CreateHandler(db);

        var model = CreatePostEditModel(PostStatus.Draft);
        model.Action = PostSaveAction.Publish;
        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        var post = await db.Post.SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);
        Assert.StartsWith("test-post-", post.Slug);
        Assert.NotEqual("test-post", post.Slug);
        Assert.Contains(post.Slug, result.RouteLink);
    }

    [Fact]
    public async Task HandleAsync_ResolvesAllTagsInOneQueryAndKeepsExistingDisplayNames()
    {
        var ct = TestContext.Current.CancellationToken;
        var selects = 0;
        var options = new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite("Data Source=:memory:")
            .LogTo((id, _) => id == RelationalEventId.CommandExecuted, data =>
            {
                if (((CommandExecutedEventData)data).Command.CommandText.StartsWith("SELECT", StringComparison.Ordinal))
                    selects++;
            }).Options;
        await using var db = new BlogDbContext(options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        db.Tag.AddRange(
            new TagEntity { Id = 11, DisplayName = "Azure", NormalizedName = "azure" },
            new TagEntity { Id = 12, DisplayName = "AZURE", NormalizedName = "azure" },
            new TagEntity { Id = 13, DisplayName = "C#", NormalizedName = "c-sharp" });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var model = CreatePostEditModel(PostStatus.Draft);
        model.Tags = " azure,Azure,C-sharp,C#,New,new,More";
        selects = 0;

        var result = await CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct);

        Assert.Equal(1, selects);
        var post = await db.Post.AsNoTracking().Include(p => p.Tags).SingleAsync(p => p.Id == result.Id, ct);
        Assert.Equal(["Azure", "C#", "More", "New"], post.Tags.Select(t => t.DisplayName).Order());
        Assert.Equal(5, await db.Tag.CountAsync(ct));
    }

    [Fact]
    public async Task HandleAsync_AssignsCategoriesAndCreatesTags()
    {
        using var db = CreateDbContext();
        var categoryId = 100;
        db.Category.Add(new CategoryEntity
        {
            Id = categoryId,
            Slug = "dotnet",
            DisplayName = ".NET",
            Note = ".NET posts"
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = CreateHandler(db);
        var model = CreatePostEditModel(PostStatus.Draft);
        model.SelectedCatIds = [categoryId];
        model.Tags = "dotnet,aspnetcore";

        var result = await handler.HandleAsync(new CreatePostCommand(model), TestContext.Current.CancellationToken);

        var post = await db.Post
            .Include(p => p.PostCategory)
            .Include(p => p.Tags)
            .SingleAsync(p => p.Id == result.Id, TestContext.Current.CancellationToken);

        Assert.Collection(post.PostCategory, pc => Assert.Equal(categoryId, pc.CategoryId));
        Assert.NotEqual(Guid.Empty, post.Id);
        Assert.All(post.PostCategory, pc => Assert.Equal(post.Id, pc.PostId));
        Assert.Equal(2, post.Tags.Count);
        Assert.Contains(post.Tags, t => t.DisplayName == "dotnet");
        Assert.Contains(post.Tags, t => t.DisplayName == "aspnetcore");
    }

    [Theory]
    [InlineData((PostStatus)0)]
    [InlineData((PostStatus)2)]
    [InlineData((PostStatus)4)]
    [InlineData((PostStatus)99)]
    public async Task HandleAsync_InvalidWriteStatus_DoesNotCreatePost(PostStatus status)
    {
        using var db = CreateDbContext();
        var handler = CreateHandler(db);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            handler.HandleAsync(new CreatePostCommand(CreatePostEditModel(status)), TestContext.Current.CancellationToken));

        Assert.Empty(await db.Post.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_PublishedCurrentStatus_RejectsCreation()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var model = CreatePostEditModel(PostStatus.Published);
        await Assert.ThrowsAsync<PostChangedException>(() => CreateHandler(db).HandleAsync(new CreatePostCommand(model), ct));
        Assert.Empty(await db.Post.ToListAsync(ct));
    }

    private static CreatePostCommandHandler CreateHandler(BlogDbContext db)
    {
        var logger = new Mock<ILogger<CreatePostCommandHandler>>();
        return new CreatePostCommandHandler(db, logger.Object, Mock.Of<IEventMediator>());
    }

    private static PostEditModel CreatePostEditModel(PostStatus postStatus)
    {
        return new PostEditModel
        {
            Title = "Test Post",
            Slug = "test-post",
            Author = "Author",
            SelectedCatIds = [],
            EnableComment = true,
            EditorContent = "Hello world",
            PostStatus = postStatus,
            ContentType = "html",
            Featured = false,
            FeedIncluded = true,
            Tags = string.Empty,
            LanguageCode = "en-us",
            Abstract = "Abstract"
        };
    }

    private static PostEntity CreatePostEntity(Guid id, PostStatus status, string slug, DateTime? pubDateUtc = null)
    {
        return new PostEntity
        {
            Id = id,
            Title = "Existing Post",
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
            PostStatus = status,
            IsDeleted = false,
            RouteLink = pubDateUtc.HasValue ? $"{pubDateUtc:yyyy/M/d}/{slug}" : null,
            ContentType = "html"
        };
    }
}
