using System.Security.Cryptography;

namespace Moonglade.Features.Page;

internal static class PageStyleSheet
{
    internal static async Task<StyleSheetEntity> FindAsync(BlogDbContext db, string cssId, CancellationToken ct) =>
        Guid.TryParse(cssId, out var id) ? await db.StyleSheet.FindAsync([id], ct) : null;

    internal static async Task ApplyAsync(BlogDbContext db, PageEntity page, string content, DateTime now, CancellationToken ct)
    {
        var existing = await FindAsync(db, page.CssId, ct);

        if (string.IsNullOrWhiteSpace(content))
        {
            if (existing is not null) db.StyleSheet.Remove(existing);
            page.CssId = string.Empty;
            return;
        }

        var css = content.Trim();
        var styleSheet = existing ?? new StyleSheetEntity { Id = Guid.NewGuid() };
        var friendlyName = $"page_{page.Slug}";
        styleSheet.FriendlyName = friendlyName[..Math.Min(32, friendlyName.Length)];
        styleSheet.CssContent = css;
        styleSheet.Hash = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes($"{page.Slug}_{css}")));
        styleSheet.LastModifiedTimeUtc = now;
        if (existing is null) db.StyleSheet.Add(styleSheet);

        page.CssId = styleSheet.Id.ToString();
    }
}
