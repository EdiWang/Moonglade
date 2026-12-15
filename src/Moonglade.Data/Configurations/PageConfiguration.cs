using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Moonglade.Data.Entities;

namespace Moonglade.Data.Configurations;

public class PageConfiguration : IEntityTypeConfiguration<PageEntity>
{
    public void Configure(EntityTypeBuilder<PageEntity> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Title).HasMaxLength(PageEntity.TitleMaxLength);
        builder.Property(e => e.Slug).HasMaxLength(PageEntity.SlugMaxLength);
        builder.HasIndex(e => e.Slug).IsUnique().HasDatabaseName("UX_BlogPage_Slug");
        builder.Property(e => e.CssId).HasMaxLength(64).IsConcurrencyToken();
        builder.Property(e => e.UpdateTimeUtc).IsConcurrencyToken();
        builder.Property(e => e.MetaDescription).HasMaxLength(PageEntity.DescriptionMaxLength);
        builder.Property(e => e.HtmlContent).IsRequired();
        builder.Property(e => e.IsDeleted).IsConcurrencyToken();
        builder.Property(e => e.DeletedAtUtc).IsConcurrencyToken();
    }
}
