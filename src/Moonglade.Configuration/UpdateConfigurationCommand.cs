using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using Microsoft.Extensions.Logging;
using Moonglade.Data;
using System.ComponentModel.DataAnnotations;

namespace Moonglade.Configuration;

public record UpdateConfigurationCommand : ICommand<ConfigurationSaveResult>
{
    public object Settings { get; }
    internal string ExpectedMenuRevision { get; }

    private UpdateConfigurationCommand(object settings, string expectedMenuRevision = null)
    {
        Settings = settings;
        ExpectedMenuRevision = expectedMenuRevision;
    }

    public static UpdateConfigurationCommand Create<T>(T settings) where T : IBlogSettings<T>
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings);
    }

    public static UpdateConfigurationCommand PublishMenu(CustomMenuSettings settings, string expectedRevision) =>
        new(settings, expectedRevision);
}

public sealed class MenuRevisionConflictException : Exception;

public class UpdateConfigurationCommandHandler(
    BlogDbContext db,
    BlogConfig blogConfig,
    IEventMediator eventMediator,
    ConfigurationWriteGate gate,
    ILogger<UpdateConfigurationCommandHandler> logger)
    : ICommandHandler<UpdateConfigurationCommand, ConfigurationSaveResult>,
        ICommandHandler<PatchConfigurationCommand, ConfigurationSaveResult>
{
    public Task<ConfigurationSaveResult> HandleAsync(UpdateConfigurationCommand request, CancellationToken ct) =>
        SaveAsync(request.Settings.GetType(), _ => request.Settings, ct, request.ExpectedMenuRevision);

    public Task<ConfigurationSaveResult> HandleAsync(PatchConfigurationCommand request, CancellationToken ct) =>
        SaveAsync(request.SettingsType, request.Apply, ct);

    private async Task<ConfigurationSaveResult> SaveAsync(Type settingsType, Func<object, object> replace,
        CancellationToken ct, string expectedMenuRevision = null)
    {
        var name = settingsType.Name;
        await gate.WaitAsync(ct);
        try
        {
            var property = typeof(BlogSettingsSnapshot).GetProperty(name)
                ?? throw new InvalidOperationException($"Unknown blog setting '{name}'.");
            var current = blogConfig.Capture();
            var previous = property.GetValue(current);
            var settings = replace(previous);
            Validator.ValidateObject(settings, new ValidationContext(settings), true);

            if (expectedMenuRevision is not null)
            {
                var currentMenuRevision = ((CustomMenuSettings)previous).GetRevision();
                if (currentMenuRevision != expectedMenuRevision && currentMenuRevision != ((CustomMenuSettings)settings).GetRevision())
                    throw new MenuRevisionConflictException();
            }

            var result = SettingsChangeProjection.Compare(previous, settings);

            var candidate = current with { };
            property.SetValue(candidate, settings);

            var entity = await db.BlogConfiguration.SingleOrDefaultAsync(p => p.CfgKey == name, ct)
                ?? throw new InvalidOperationException($"Configuration '{name}' was not found.");

            var json = settings.ToJson();
            var changed = entity.CfgValue != json;
            if (changed)
            {
                entity.CfgValue = json;
                entity.LastModifiedTimeUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);

            blogConfig.Publish(candidate);

            // Commit and runtime publication must precede invalidation, even if the client disconnects.
            if (changed)
                await eventMediator.PublishAsync(new ConfigurationChangedEvent([name]), CancellationToken.None);

            logger.LogInformation("Configuration updated successfully: {Name}", name);
            return result;
        }
        catch (Exception ex) when (ex is not MenuRevisionConflictException)
        {
            logger.LogError(ex, "Failed to update configuration {Name}", name);
            throw;
        }
        finally
        {
            gate.Release();
        }
    }
}
