using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Features.Page;

public record PageProperties(
    [Required, MaxLength(128)] string Title,
    [Required, MaxLength(256)] string MetaDescription,
    [property: JsonRequired] bool HideSidebar,
    [property: JsonRequired] DateTimeOffset? ExpectedUpdateTimeUtc);

public record UpdatePagePropertiesCommand(Guid Id, PageProperties Properties) : ICommand<PageEntity>;

public class UpdatePagePropertiesCommandHandler(BlogDbContext db, IEventMediator events)
    : ICommandHandler<UpdatePagePropertiesCommand, PageEntity>
{
    public async Task<PageEntity> HandleAsync(UpdatePagePropertiesCommand request, CancellationToken ct)
    {
        var page = await db.BlogPage.SingleOrDefaultAsync(p => p.Id == request.Id && !p.IsDeleted, ct);
        if (page is null) return null;

        var properties = request.Properties;
        if (page.UpdateTimeUtc != properties.ExpectedUpdateTimeUtc?.UtcDateTime)
            throw new PageChangedException();

        page.Title = properties.Title.Trim();
        page.MetaDescription = properties.MetaDescription.Trim();
        page.HideSidebar = properties.HideSidebar;
        page.UpdateTimeUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(new PageChangedEvent(), CancellationToken.None);
        return page;
    }
}
