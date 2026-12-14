using Moonglade.Configuration;
using Moonglade.Web.Controllers;

namespace Moonglade.Web.Tests.Controllers;

public class PageMenuReferencesTests
{
    [Fact]
    public void ByPath_ListsOnlyActiveSameOriginLinksAndSkipsDropdownTarget()
    {
        var origin = new Uri("https://example.test/");
        var settings = new CustomMenuSettings
        {
            IsEnabled = true,
            Menus =
            [
                new Menu { Title = "About", Url = "/page/About/?source=menu#top" },
                new Menu
                {
                    Title = "More", Url = "/page/about",
                    SubMenus =
                    [
                        new SubMenu { Title = "Bio", Url = "https://example.test/page/about" },
                        new SubMenu { Title = "External", Url = "https://other.test/page/about" }
                    ]
                }
            ]
        };

        var paths = PageMenuReferences.ByPath(settings, origin);

        Assert.Equal(["About", "More › Bio"], paths["/page/about"]);
        Assert.Empty(PageMenuReferences.ByPath(settings with { IsEnabled = false }, origin));
    }
}
