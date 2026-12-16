using Edi.CacheAside.InMemory;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Queries;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moonglade.ActivityLog;
using Moonglade.BackgroundServices;
using Moonglade.Configuration;
using Moonglade.Data;
using Moonglade.Data.Entities;
using Moonglade.Features.Category;
using Moonglade.Features.Page;
using Moonglade.Features.Post;
using Moonglade.Features.Tag;
using Moonglade.Syndication;
using Moonglade.Theme;
using Moonglade.Utils;
using Moonglade.Web.Controllers;
using Moonglade.Web.Extensions;
using Moonglade.Web.Handlers;
using Moonglade.Web.Pages;
using Moonglade.Web.Services;

namespace Moonglade.Web.Tests.Caching;

public partial class PostCacheInvalidationTests
{
    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("publish")]
    [InlineData("unpublish")]
    [InlineData("recycle")]
    [InlineData("restore")]
    [InlineData("delete")]
    [InlineData("empty")]
    [InlineData("cancel")]
    [InlineData("reschedule")]
    [InlineData("scheduled-publish")]
    [InlineData("category-update")]
    [InlineData("category-delete")]
    [InlineData("tag-update")]
    [InlineData("tag-delete")]
    [InlineData("tag-unlink")]
    [InlineData("tag-save-unlinks")]
    public async Task SuccessfulWrite_InvalidatesAllPostCachesAndPreservesUnrelatedCaches(string operation)
    {
        using var environment = await TestEnvironment.CreateAsync();
        using var scope = environment.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = await db.Post.SingleAsync(TestContext.Current.CancellationToken);
        if (operation == "publish") post.PostStatus = PostStatus.Draft;
        if (operation is "cancel" or "reschedule" or "scheduled-publish")
        {
            post.PostStatus = PostStatus.Draft;
            post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddMinutes(-1);
        }
        post.IsDeleted = operation is "restore" or "empty" or "delete";
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var keys = environment.PrimeCaches();
        var mediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        var ct = TestContext.Current.CancellationToken;

        Task write = operation switch
        {
            "create" => mediator.SendAsync(new CreatePostCommand(environment.EditModel(PostStatus.Draft)), ct),
            "update" => mediator.SendAsync(new UpdatePostCommand(post.Id, environment.EditModel()) { ExpectedModifiedUtc = post.LastModifiedUtc }, ct),
            "publish" => mediator.SendAsync(new PublishPostCommand(post.Id), ct),
            "unpublish" => mediator.SendAsync(new UnpublishPostCommand(post.Id), ct),
            "recycle" => mediator.SendAsync(new DeletePostCommand(post.Id, SoftDelete: true), ct),
            "restore" => mediator.SendAsync(new RestorePostCommand(post.Id), ct),
            "delete" => mediator.SendAsync(new DeletePostCommand(post.Id), ct),
            "empty" => mediator.SendAsync(new EmptyRecycleBinCommand(), ct),
            "cancel" => mediator.SendAsync(new ChangeScheduleCommand(post.Id, ScheduleAction.Cancel,
                post.ScheduledPublishTimeUtc, post.LastModifiedUtc, null), ct),
            "reschedule" => mediator.SendAsync(new ChangeScheduleCommand(post.Id, ScheduleAction.Reschedule,
                post.ScheduledPublishTimeUtc, post.LastModifiedUtc, DateTime.UtcNow.AddHours(1)), ct),
            "scheduled-publish" => mediator.SendAsync(new PublishScheduledPostCommand(), ct),
            "category-update" => mediator.SendAsync(new UpdateCategoryCommand
            {
                Id = environment.CategoryId,
                DisplayName = "Updated category",
                Slug = "updated"
            }, ct),
            "category-delete" => mediator.SendAsync(new DeleteCategoryCommand(environment.CategoryId), ct),
            "tag-update" => mediator.SendAsync(new UpdateTagCommand(environment.TagId, "updated"), ct),
            "tag-delete" => mediator.SendAsync(new DeleteTagCommand(environment.TagId), ct),
            "tag-unlink" => mediator.SendAsync(new UnlinkTagPostCommand(environment.TagId, post.Id), ct),
            "tag-save-unlinks" => mediator.SendAsync(new UpdateTagCommand(environment.TagId, null, [post.Id]), ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        await write;

        foreach (var (partition, key) in keys)
        {
            Assert.Equal("fresh", environment.Cache.GetOrCreate(partition, environment.CacheKey(partition, key), () => "fresh"));
        }
        Assert.Equal("1:probe", environment.Invalidator.GetCacheKey("probe"));
        foreach (var key in TestEnvironment.UnrelatedKeys)
        {
            Assert.Equal("preserved", environment.Cache.GetOrCreate("General", key, () => "missing"));
        }
        Assert.Equal("preserved", environment.Cache.GetOrCreate("Page", "about", () => "missing"));
    }

    [Theory]
    [InlineData("unpublish")]
    [InlineData("recycle")]
    [InlineData("delete")]
    [InlineData("rename")]
    public async Task PublicPost_AfterRemovalOrSlugChange_OldUrlReturnsNotFound(string operation)
    {
        using var environment = await TestEnvironment.CreateAsync();
        Assert.IsType<PageResult>(await environment.ReadPostAsync());
        using var scope = environment.Services.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        var ct = TestContext.Current.CancellationToken;

        if (operation == "delete")
            await mediator.SendAsync(new DeletePostCommand(environment.PostId, SoftDelete: true), ct);

        Task write = operation switch
        {
            "unpublish" => mediator.SendAsync(new UnpublishPostCommand(environment.PostId), ct),
            "recycle" => mediator.SendAsync(new DeletePostCommand(environment.PostId, SoftDelete: true), ct),
            "delete" => mediator.SendAsync(new DeletePostCommand(environment.PostId), ct),
            "rename" => mediator.SendAsync(new UpdatePostCommand(environment.PostId, environment.EditModel()) { ExpectedModifiedUtc = environment.PublishDateUtc }, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        await write;

        Assert.IsType<NotFoundResult>(await environment.ReadPostAsync());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "tech")]
    [InlineData(true, "tech")]
    public async Task Feed_AfterPostUpdate_ContainsNewTitle(bool atom, string? category)
    {
        using var environment = await TestEnvironment.CreateAsync();
        Assert.Contains("Old title", await environment.ReadFeedAsync(atom, category));
        using var scope = environment.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ICommandMediator>()
            .SendAsync(new UpdatePostCommand(environment.PostId, environment.EditModel()) { ExpectedModifiedUtc = environment.PublishDateUtc }, TestContext.Current.CancellationToken);

        var xml = await environment.ReadFeedAsync(atom, category);

        Assert.Contains("New title", xml);
        Assert.DoesNotContain("Old title", xml);
    }

    [Fact]
    public async Task ScheduledBatch_PublishesBothPostsAndInvalidatesSitemapOnce()
    {
        using var environment = await TestEnvironment.CreateAsync();
        using var scope = environment.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = await db.Post.SingleAsync(TestContext.Current.CancellationToken);
        post.PostStatus = PostStatus.Draft;
        post.ScheduledPublishTimeUtc = DateTime.UtcNow.AddMinutes(-1);
        post.RouteLink = null;
        var secondPost = TestEnvironment.CreatePost(Guid.NewGuid(), environment.PublishDateUtc);
        secondPost.PostStatus = PostStatus.Draft;
        secondPost.Slug = "second-post";
        secondPost.ScheduledPublishTimeUtc = post.ScheduledPublishTimeUtc;
        secondPost.RouteLink = null;
        db.Post.Add(secondPost);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        environment.PrimeCaches();

        await scope.ServiceProvider.GetRequiredService<ICommandMediator>()
            .SendAsync(new PublishScheduledPostCommand(), TestContext.Current.CancellationToken);

        Assert.Equal(2, await db.Post.CountAsync(p => p.PostStatus == PostStatus.Published, TestContext.Current.CancellationToken));
        Assert.Equal("1:probe", environment.Invalidator.GetCacheKey("probe"));
        Assert.Contains("Old title", await environment.ReadFeedAsync(false, null));
        var sitemap = await SiteMapMapHandler.Handle(new DefaultHttpContext(),
            environment.Services.GetRequiredService<IBlogConfig>(), environment.Cache, environment.Invalidator, db);
        Assert.Contains("second-post", Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult>(sitemap).ResponseContent);
    }

    [Fact]
    public async Task MissingObjectsEmptyBatchesAndViewCounts_KeepCaches()
    {
        using var environment = await TestEnvironment.CreateAsync();
        using var scope = environment.Services.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        var ct = TestContext.Current.CancellationToken;
        var missing = Guid.NewGuid();
        environment.PrimeCaches();

        await Assert.ThrowsAsync<PostChangedException>(() => mediator.SendAsync(new PublishPostCommand(missing), ct));
        await Assert.ThrowsAsync<PostChangedException>(() => mediator.SendAsync(new UnpublishPostCommand(missing), ct));
        await Assert.ThrowsAsync<RecycleBinChangedException>(() => mediator.SendAsync(new DeletePostCommand(missing), ct));
        await Assert.ThrowsAsync<RecycleBinChangedException>(() => mediator.SendAsync(new RestorePostCommand(missing), ct));
        Assert.Equal(ScheduleResult.Conflict, await mediator.SendAsync(new ChangeScheduleCommand(
            environment.PostId, ScheduleAction.Cancel, null, null, null), ct));
        Assert.Equal(ScheduleResult.Conflict, await mediator.SendAsync(new ChangeScheduleCommand(
            environment.PostId, ScheduleAction.Reschedule, null, null, DateTime.UtcNow.AddHours(1)), ct));
        await mediator.SendAsync(new DeleteCategoryCommand(int.MaxValue), ct);
        await mediator.SendAsync(new UpdateCategoryCommand { Id = int.MaxValue }, ct);
        await mediator.SendAsync(new DeleteTagCommand(int.MaxValue), ct);
        await mediator.SendAsync(new UpdateTagCommand(int.MaxValue, "missing"), ct);
        await mediator.SendAsync(new EmptyRecycleBinCommand(), ct);
        await mediator.SendAsync(new PublishScheduledPostCommand(), ct);
        Assert.Equal(1, await mediator.SendAsync(new AddRequestCountCommand(environment.PostId), ct));
        Assert.Equal(1, await mediator.SendAsync(new AddViewCountCommand(environment.PostId), ct));

        Assert.Equal("0:probe", environment.Invalidator.GetCacheKey("probe"));
        Assert.Equal("cached", environment.Cache.GetOrCreate("General", environment.CacheKey("General", "rss"), () => "missing"));
    }

    [Fact]
    public async Task DatabaseWriteFailure_LeavesCachedPublicPostIntact()
    {
        using var environment = await TestEnvironment.CreateAsync();
        Assert.IsType<PageResult>(await environment.ReadPostAsync());
        using var scope = environment.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER reject_post_write BEFORE UPDATE ON Post BEGIN SELECT RAISE(ABORT, 'Write rejected'); END;",
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<ICommandMediator>()
            .SendAsync(new UnpublishPostCommand(environment.PostId), TestContext.Current.CancellationToken));

        Assert.Equal("0:probe", environment.Invalidator.GetCacheKey("probe"));
        Assert.IsType<PageResult>(await environment.ReadPostAsync());
    }

    [Fact]
    public async Task CallerCancelledAfterCommit_StillInvalidatesCache()
    {
        using var cancellation = new CancellationTokenSource();
        var interceptor = new CancelAfterSaveInterceptor(cancellation);
        using var environment = await TestEnvironment.CreateAsync(interceptor);
        environment.PrimeCaches();
        using var scope = environment.Services.CreateScope();
        interceptor.Enabled = true;

        var mediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        await mediator.SendAsync(new UnpublishPostCommand(environment.PostId), cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal("1:probe", environment.Invalidator.GetCacheKey("probe"));
        Assert.IsType<NotFoundResult>(await environment.ReadPostAsync());
    }

    [Fact]
    public async Task PublicPageAndSiteMap_RefreshAfterPageChangesAndPreserveArticleCaches()
    {
        var ct = TestContext.Current.CancellationToken;
        using var environment = await TestEnvironment.CreateAsync();
        environment.PrimeCaches();
        using var scope = environment.Services.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
        var request = new EditPageRequest
        {
            Title = "About",
            Slug = "about",
            RawHtmlContent = "<p>About</p>",
            CssContent = "body { color: red; }",
            IsPublished = true
        };

        Assert.IsType<NotFoundResult>(await ReadPageAsync("about"));
        Assert.DoesNotContain("/page/about", await ReadSiteMapAsync());
        var pageId = await mediator.SendAsync(new CreatePageCommand(request), ct);
        Assert.IsType<PageResult>(await ReadPageAsync("about"));
        Assert.Contains("/page/about", await ReadSiteMapAsync());

        request.Slug = "profile";
        await mediator.SendAsync(new UpdatePageCommand(pageId, request), ct);
        Assert.IsType<NotFoundResult>(await ReadPageAsync("about"));
        Assert.IsType<PageResult>(await ReadPageAsync("profile"));
        var sitemap = await ReadSiteMapAsync();
        Assert.DoesNotContain("/page/about", sitemap);
        Assert.Contains("/page/profile", sitemap);

        request.IsPublished = false;
        await mediator.SendAsync(new UpdatePageCommand(pageId, request), ct);
        Assert.IsType<NotFoundResult>(await ReadPageAsync("profile"));
        Assert.DoesNotContain("/page/profile", await ReadSiteMapAsync());

        request.IsPublished = true;
        await mediator.SendAsync(new UpdatePageCommand(pageId, request), ct);
        Assert.IsType<PageResult>(await ReadPageAsync("profile"));
        Assert.Contains("/page/profile", await ReadSiteMapAsync());

        await mediator.SendAsync(new DeletePageCommand(pageId, SoftDelete: true), ct);
        Assert.IsType<NotFoundResult>(await ReadPageAsync("profile"));
        Assert.DoesNotContain("/page/profile", await ReadSiteMapAsync());

        await mediator.SendAsync(new RestorePageCommand(pageId), ct);
        Assert.IsType<PageResult>(await ReadPageAsync("profile"));
        Assert.Contains("/page/profile", await ReadSiteMapAsync());
        Assert.Equal("cached", environment.Cache.GetOrCreate("General", environment.CacheKey("General", "rss"), () => "missing"));
        Assert.Equal("cached", environment.Cache.GetOrCreate("Post", environment.Invalidator.GetCacheKey("old-post"), () => "missing"));

        async Task<IActionResult> ReadPageAsync(string slug)
        {
            using var readScope = environment.Services.CreateScope();
            var model = ActivatorUtilities.CreateInstance<BlogPageModel>(readScope.ServiceProvider);
            model.PageContext = new PageContext { HttpContext = new DefaultHttpContext() };
            return await model.OnGetAsync(slug);
        }

        async Task<string> ReadSiteMapAsync()
        {
            using var readScope = environment.Services.CreateScope();
            var http = new DefaultHttpContext();
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("blog.example.com");
            var result = Assert.IsType<ContentHttpResult>(await SiteMapMapHandler.Handle(http,
                readScope.ServiceProvider.GetRequiredService<IBlogConfig>(), environment.Cache, environment.Invalidator,
                readScope.ServiceProvider.GetRequiredService<BlogDbContext>()));
            return result.ResponseContent!;
        }
    }

    [Theory]
    [InlineData("Post", "old-post")]
    [InlineData("Page", "about")]
    [InlineData("RssCategory", "tech")]
    [InlineData("AtomCategory", "tech")]
    [InlineData("General", "rss")]
    [InlineData("General", "atom")]
    [InlineData("General", "sitemap")]
    public async Task InvalidationDuringCacheFill_OldQueryCannotPopulateCurrentVersion(string partition, string key)
    {
        using var environment = await TestEnvironment.CreateAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string CurrentKey() => environment.CacheKey(partition, key);
        var pending = environment.Cache.GetOrCreateAsync(partition, CurrentKey(), async () =>
        {
            started.SetResult();
            await finish.Task;
            return "stale";
        }, TimeSpan.FromMinutes(1));
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        if (partition == "Page")
        {
            environment.Services.GetRequiredService<PageCacheInvalidator>().Invalidate();
        }
        else
        {
            environment.Invalidator.Invalidate();
        }

        finish.SetResult();
        await pending;

        Assert.Equal("fresh", await environment.Cache.GetOrCreateAsync(partition,
            CurrentKey(), () => Task.FromResult("fresh")));
    }

    private sealed class TestEnvironment(SqliteConnection connection, ServiceProvider services) : IDisposable
    {
        public static readonly string[] UnrelatedKeys = ["0:theme", "avatar", "widgets", "site-verification:test.txt"];
        public ServiceProvider Services { get; } = services;
        public ICacheAside Cache => Services.GetRequiredService<ICacheAside>();
        public PostCacheInvalidator Invalidator => Services.GetRequiredService<PostCacheInvalidator>();
        public Guid PostId { get; } = Guid.NewGuid();
        public int CategoryId { get; } = 100;
        public int TagId { get; private set; }
        public DateTime PublishDateUtc { get; } = DateTime.UtcNow.AddDays(-1);

        public static async Task<TestEnvironment> CreateAsync(params IInterceptor[] interceptors)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<BlogDbContext>(options => options.UseSqlite(connection).AddInterceptors(interceptors));
            services.AddSingleton(TimeProvider.System);
            services.Configure<Moonglade.Auth.AuthenticationSettings>(options => options.Totp.Required = false);
            services.AddSingleton<Moonglade.Auth.ILocalAccountTotpService, Moonglade.Auth.LocalAccountTotpService>();
            services.AddScoped<Moonglade.Auth.OwnerAccountStore>();
            services.AddScoped<Moonglade.Auth.IOwnerProfileReader>(provider => provider.GetRequiredService<Moonglade.Auth.OwnerAccountStore>());
            services.AddInMemoryCacheAside();
            services.AddSingleton<IBlogConfig>(sp => sp.GetRequiredService<BlogConfig>());
            services.AddSingleton<PostCacheInvalidator>();
            services.AddSingleton<PageCacheInvalidator>();
            services.AddSingleton<ThemeCacheInvalidator>();
            services.AddSingleton<ScheduledPublishWakeUp>();
            services.AddSingleton<CannonService>();
            services.AddSingleton<PostPublicationDispatcher>();
            services.AddSingleton<ConfigurationWriteGate>();
            services.AddSingleton(new BlogConfig(new BlogSettingsSnapshot
            {
                GeneralSettings = GeneralSettings.DefaultValue,
                SEOSettings = SEOSettings.DefaultValue,
                ContentSettings = new ContentSettings { EnableViewCount = false },
                FeedSettings = new FeedSettings { FeedItemCount = 20 }
            }));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                [new("PostCacheMinutes", "60"), new("PagesCacheMinutes", "20"), new("WidgetCacheMinutes", "30")]).Build();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddMoongladePageCacheOptions(configuration);
            services.AddHttpContextAccessor();
            services.AddSyndication();
            services.AddLiteBus(bus =>
            {
                bus.AddMessaging(_ => { });
                bus.AddCommands(module =>
                {
                    module.RegisterFromAssembly(typeof(CreatePostCommand).Assembly);
                    module.RegisterFromAssembly(typeof(UpdateConfigurationCommand).Assembly);
                    module.RegisterFromAssembly(typeof(CreateActivityLogCommand).Assembly);
                });
                bus.AddQueries(module =>
                {
                    module.RegisterFromAssembly(typeof(GetPostBySlugQuery).Assembly);
                    module.RegisterFromAssembly(typeof(GetRssStringQuery).Assembly);
                    module.RegisterFromAssembly(typeof(GetSiteThemeStyleSheetQuery).Assembly);
                });
                bus.AddEvents(module => module.RegisterFromAssembly(typeof(PostChangedEventHandler).Assembly));
            });
            var environment = new TestEnvironment(connection, services.BuildServiceProvider());
            using var scope = environment.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            db.BlogAccount.Add(new Moonglade.Data.Entities.BlogAccountEntity
            {
                Id = Guid.NewGuid(),
                Email = "owner@example.test",
                NormalizedEmail = "OWNER@EXAMPLE.TEST",
                Revision = Guid.NewGuid()
            });
            var config = environment.Services.GetRequiredService<IBlogConfig>();
            foreach (var property in typeof(BlogSettingsSnapshot).GetProperties())
                db.BlogConfiguration.Add(new BlogConfigurationEntity
                {
                    CfgKey = property.Name,
                    CfgValue = property.GetValue(config.Capture()).ToJson(),
                    LastModifiedTimeUtc = DateTime.UtcNow
                });
            var post = CreatePost(environment.PostId, environment.PublishDateUtc);
            var category = new CategoryEntity { Id = environment.CategoryId, DisplayName = "Tech", Slug = "tech" };
            var tag = new TagEntity { DisplayName = "original", NormalizedName = "original" };
            post.PostCategory.Add(new PostCategoryEntity { Category = category, PostId = post.Id, CategoryId = category.Id });
            post.Tags.Add(tag);
            db.Post.Add(post);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            environment.TagId = tag.Id;
            return environment;
        }

        public (string Partition, string Key)[] PrimeCaches()
        {
            (string, string)[] keys =
            [
                ("Post", "old-post"),
                ("General", "rss"),
                ("General", "atom"),
                ("General", "sitemap"),
                ("RssCategory", "tech"),
                ("AtomCategory", "tech")
            ];
            foreach (var (partition, key) in keys) Cache.GetOrCreate(partition, CacheKey(partition, key), () => "cached");
            foreach (var key in UnrelatedKeys) Cache.GetOrCreate("General", key, () => "preserved");
            Cache.GetOrCreate("Page", "about", () => "preserved");
            return keys;
        }

        public string CacheKey(string partition, string key)
        {
            if (partition == "Post") return Invalidator.GetCacheKey(key);
            if (partition == "Page") return Services.GetRequiredService<PageCacheInvalidator>().GetCacheKey(key);
            var settings = Services.GetRequiredService<IBlogConfig>().Capture();
            return key == "sitemap" ? Invalidator.GetSiteMapCacheKey(settings) : Invalidator.GetFeedCacheKey(key, settings);
        }

        public async Task<IActionResult> ReadPostAsync()
        {
            using var scope = Services.CreateScope();
            var model = ActivatorUtilities.CreateInstance<PostModel>(scope.ServiceProvider);
            model.PageContext = new PageContext
            {
                HttpContext = new DefaultHttpContext(),
                ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
            };
            return await model.OnGetAsync(PublishDateUtc.Year, PublishDateUtc.Month, PublishDateUtc.Day, "old-post");
        }

        public async Task<string> ReadFeedAsync(bool atom, string? category)
        {
            var result = await ReadSubscriptionAsync(atom ? "atom" : "rss", category);
            return Assert.IsType<ContentResult>(result).Content!;
        }

        public async Task<IActionResult> ReadSubscriptionAsync(string format, string? category = null)
        {
            using var scope = Services.CreateScope();
            var context = new DefaultHttpContext();
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("blog.example.com");
            Services.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
            var controller = ActivatorUtilities.CreateInstance<SubscriptionController>(scope.ServiceProvider);
            controller.ControllerContext = new ControllerContext { HttpContext = context };
            return format switch
            {
                "atom" => await controller.Atom(category),
                "rss" => await controller.Rss(category),
                "opml" => await controller.Opml(),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
        }

        public PostEditModel EditModel(PostStatus status = PostStatus.Published) => new()
        {
            PostId = PostId,
            Title = "New title",
            Slug = "new-post",
            Author = "Test author",
            EditorContent = "New content",
            Abstract = "New abstract",
            PostStatus = status,
            ContentType = "html",
            FeedIncluded = true,
            LanguageCode = "en-us",
            SelectedCatIds = [CategoryId],
            Tags = "original"
        };

        public static PostEntity CreatePost(Guid id, DateTime publishDateUtc) => new()
        {
            Id = id,
            Title = "Old title",
            Slug = "old-post",
            Author = "Test author",
            PostContent = "Old content",
            ContentAbstract = "Old abstract",
            PostStatus = PostStatus.Published,
            PubDateUtc = publishDateUtc,
            CreateTimeUtc = publishDateUtc,
            LastModifiedUtc = publishDateUtc,
            RouteLink = UrlHelper.GenerateRouteLink(publishDateUtc, "old-post"),
            IsFeedIncluded = true,
            ContentLanguageCode = "en-us",
            ContentType = "html"
        };

        public void Dispose()
        {
            Services.Dispose();
            connection.Dispose();
        }
    }

    private sealed class CancelAfterSaveInterceptor(CancellationTokenSource cancellation) : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (Enabled) cancellation.Cancel();
            return ValueTask.FromResult(result);
        }
    }
}
