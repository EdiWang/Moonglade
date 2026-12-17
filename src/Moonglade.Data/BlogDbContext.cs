using LiteBus.Outbox.Storage.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Moonglade.Data.Configurations;
using Moonglade.Data.Entities;

namespace Moonglade.Data;

public class BlogDbContext : DbContext, IDataProtectionKeyContext, IOutboxDbContext
{
    public BlogDbContext()
    {
    }

    public BlogDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public virtual DbSet<CategoryEntity> Category { get; set; }
    public virtual DbSet<CommentEntity> Comment { get; set; }
    public virtual DbSet<CommentReplyEntity> CommentReply { get; set; }
    public virtual DbSet<PostEntity> Post { get; set; }
    public virtual DbSet<PostCategoryEntity> PostCategory { get; set; }
    public virtual DbSet<PostTagEntity> PostTag { get; set; }
    public virtual DbSet<PostViewEntity> PostView { get; set; }
    public virtual DbSet<PostViewDailyEntity> PostViewDaily { get; set; }
    public virtual DbSet<TagEntity> Tag { get; set; }
    public virtual DbSet<PageEntity> BlogPage { get; set; }
    public virtual DbSet<MentionEntity> Mention { get; set; }
    public virtual DbSet<BlogThemeEntity> BlogTheme { get; set; }
    public virtual DbSet<StyleSheetEntity> StyleSheet { get; set; }
    public virtual DbSet<BlogAssetEntity> BlogAsset { get; set; }
    public virtual DbSet<BlogConfigurationEntity> BlogConfiguration { get; set; }
    public virtual DbSet<WidgetEntity> Widget { get; set; }
    public virtual DbSet<ActivityLogEntity> ActivityLog { get; set; }
    public virtual DbSet<EmailOutboxMessageEntity> EmailOutboxMessage { get; set; }
    public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();
    public virtual DbSet<SiteVerificationFileEntity> SiteVerificationFile { get; set; }
    public DbSet<OwnerAvatarEntity> OwnerAvatar { get; set; }
    public virtual DbSet<BlogAccountEntity> BlogAccount { get; set; }
    public DbSet<OwnerOidcEntity> OwnerOidc { get; set; }
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfiguration(new CategoryConfiguration());
        modelBuilder.ApplyConfiguration(new CommentConfiguration());
        modelBuilder.ApplyConfiguration(new CommentReplyConfiguration());
        modelBuilder.ApplyConfiguration(new PostConfiguration());
        modelBuilder.ApplyConfiguration(new PostCategoryConfiguration());
        modelBuilder.ApplyConfiguration(new MentionConfiguration());
        modelBuilder.ApplyConfiguration(new BlogAssetConfiguration());
        modelBuilder.ApplyConfiguration(new StyleSheetConfiguration());
        modelBuilder.ApplyConfiguration(new BlogConfigurationConfiguration());
        modelBuilder.ApplyConfiguration(new PageConfiguration());
        modelBuilder.ApplyConfiguration(new WidgetConfiguration());
        modelBuilder.ApplyConfiguration(new ActivityLogConfiguration());
        modelBuilder.ApplyConfiguration(new EmailOutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new SiteVerificationFileConfiguration());
        modelBuilder.ApplyConfiguration(new PostViewDailyConfiguration());
        modelBuilder.ApplyConfiguration(new BlogAccountConfiguration());
        BlogAccountConfiguration.ConfigureConstraints(modelBuilder);
        modelBuilder.Entity<OwnerAvatarEntity>().Property(avatar => avatar.Id).ValueGeneratedNever();
        ConfigureOwnerAvatarConstraint(modelBuilder);
        var oidc = modelBuilder.Entity<OwnerOidcEntity>();
        oidc.Property(value => value.Id).ValueGeneratedNever();
        oidc.Property(value => value.Revision).IsConcurrencyToken();
        oidc.Property(value => value.DisplayName).HasMaxLength(100);
        oidc.Property(value => value.Authority).HasMaxLength(500);
        oidc.Property(value => value.ClientId).HasMaxLength(500);
        oidc.Property(value => value.Issuer).HasMaxLength(500);
        oidc.Property(value => value.Subject).HasMaxLength(255);
        oidc.Property(value => value.AccountLabel).HasMaxLength(255);
        oidc.HasOne<BlogAccountEntity>().WithOne().HasForeignKey<OwnerOidcEntity>(value => value.OwnerId);
        ConfigureOwnerOidcConstraint(modelBuilder);
        modelBuilder
            .Entity<PostEntity>()
            .HasMany(p => p.Tags)
            .WithMany(p => p.Posts)
            .UsingEntity<PostTagEntity>(
                j => j
                    .HasOne(pt => pt.Tag)
                    .WithMany()
                    .HasForeignKey(pt => pt.TagId),
                j => j
                    .HasOne(pt => pt.Post)
                    .WithMany()
                    .HasForeignKey(pt => pt.PostId));

        modelBuilder.ConfigureUtcDateTimeContract();
    }

    protected static void ConfigureOwnerAvatarConstraint(ModelBuilder modelBuilder)
    {
        var avatar = modelBuilder.Entity<OwnerAvatarEntity>();
        var id = avatar.Property(value => value.Id).Metadata.GetColumnName();
        avatar.ToTable(table => table.HasCheckConstraint("CK_OwnerAvatar_Slot", $"{id} = {OwnerAvatarEntity.OwnerSlot}"));
    }

    protected static void ConfigureOwnerOidcConstraint(ModelBuilder modelBuilder)
    {
        var oidc = modelBuilder.Entity<OwnerOidcEntity>();
        var id = oidc.Property(value => value.Id).Metadata.GetColumnName();
        oidc.ToTable(table => table.HasCheckConstraint("CK_OwnerOidc_Slot", $"{id} = {OwnerOidcEntity.Slot}"));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateUtcDateTimeValues();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ValidateUtcDateTimeValues();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ValidateUtcDateTimeValues()
    {
        foreach (var entry in ChangeTracker.Entries()
                     .Where(entry => entry.State is EntityState.Added or EntityState.Modified))
        {
            foreach (var property in entry.Properties.Where(property =>
                         UtcDateTimeConvention.IsUtcDateTimeProperty(property.Metadata)))
            {
                if (property.CurrentValue is DateTime value && value.Kind != DateTimeKind.Utc)
                {
                    throw new InvalidOperationException(
                        $"Property '{entry.Metadata.ClrType.Name}.{property.Metadata.Name}' must contain a UTC DateTime value.");
                }
            }
        }
    }
}
