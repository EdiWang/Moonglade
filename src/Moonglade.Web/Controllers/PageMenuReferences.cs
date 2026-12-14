namespace Moonglade.Web.Controllers;

public static class PageMenuReferences
{
    public static ILookup<string, string> ByPath(CustomMenuSettings settings, Uri origin)
    {
        var links = new List<(string Path, string Label)>();
        if (settings.IsEnabled)
        {
            foreach (var menu in settings.Menus.OrderBy(m => m.DisplayOrder))
            {
                if (menu.SubMenus.Count == 0)
                    Add(menu.Url, menu.Title);
                else
                    foreach (var child in menu.SubMenus.OrderBy(m => m.Title))
                        Add(child.Url, $"{menu.Title} › {child.Title}");
            }
        }
        return links.ToLookup(link => link.Path, link => link.Label, StringComparer.OrdinalIgnoreCase);

        void Add(string url, string label)
        {
            if (!Uri.TryCreate(origin, url, out var target) || target.Scheme != origin.Scheme ||
                target.Authority != origin.Authority) return;
            links.Add((target.AbsolutePath.TrimEnd('/'), label));
        }
    }
}
