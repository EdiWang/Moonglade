using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Moonglade.Data.SqlServer.Configurations;

namespace Moonglade.Data.SqlServer;


public class SqlServerBlogDbContext : BlogDbContext
{
    private static readonly EntityFrameworkCoreOutboxStoreOptions OutboxOptions = new()
    {
        SchemaName = "dbo",
        TableName = "LitebusOutboxMessages"
    };

    public static void ConfigureOutboxStorage(EfCoreOutboxStorageModuleBuilder builder) =>
        builder.UseDbContext<SqlServerBlogDbContext>().UseOptions(OutboxOptions);

    public SqlServerBlogDbContext()
    {
    }

    public SqlServerBlogDbContext(DbContextOptions options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfiguration(new BlogThemeConfiguration());
        modelBuilder.Entity<Entities.CategoryEntity>()
            .Property(e => e.Id).UseIdentityColumn(seed: 100, increment: 1);
        Data.Configurations.UtcDateTimeConvention.ConfigureUtcDateTimeColumnType(modelBuilder, "datetime2(7)");
        modelBuilder.GetModelBuilderConfiguration(OutboxOptions, EfCoreStorageProvider.SqlServer);
    }
}
