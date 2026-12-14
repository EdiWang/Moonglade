namespace Moonglade.Features.Page;

public sealed class PageSlugConflictException : Exception;

internal static class PageSlug
{
    public static async Task<string> RequireAvailableAsync(BlogDbContext db, string value, Guid id, CancellationToken ct)
    {
        var slug = value.Trim().ToLowerInvariant();
        if (await IsTakenAsync(db, slug, id, ct)) throw new PageSlugConflictException();
        return slug;
    }

    public static async Task<string> ForCopyAsync(BlogDbContext db, string source, CancellationToken ct)
    {
        var stem = source?.Trim('-').ToLowerInvariant();
        if (string.IsNullOrEmpty(stem)) stem = "page";
        for (var number = 1; ; number++)
        {
            var suffix = number == 1 ? "-copy" : $"-copy-{number}";
            var candidate = stem[..Math.Min(stem.Length, PageEntity.SlugMaxLength - suffix.Length)].TrimEnd('-') + suffix;
            if (!await db.BlogPage.AnyAsync(p => p.Slug == candidate, ct)) return candidate;
        }
    }

    public static async Task<int> SaveAsync(BlogDbContext db, PageEntity page, CancellationToken ct)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
        {
            // Another write can claim the address between the availability check and the unique index.
            if (await IsTakenAsync(db, page.Slug, page.Id, ct)) throw new PageSlugConflictException();
            throw;
        }
    }

    private static Task<bool> IsTakenAsync(BlogDbContext db, string slug, Guid id, CancellationToken ct) =>
        db.BlogPage.AnyAsync(p => p.Id != id && p.Slug == slug, ct);
}
