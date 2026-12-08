using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Moonglade.Configuration;

public class CustomMenuSettingsJsonModel
{
    [Display(Name = "Enable custom menus")]
    public bool IsEnabled { get; set; }

    [MaxLength(CustomMenuSettings.MaxMenuJsonLength)]
    public string MenuJson { get; set; }

    [StringLength(64, MinimumLength = 64)]
    public string ExpectedRevision { get; set; }
}

public sealed record CustomMenuSettings : IBlogSettings<CustomMenuSettings>, IValidatableObject
{
    public const int MaxMenuItems = 5;
    public const int MaxMenuJsonLength = 1024;

    public bool IsEnabled { get; init; }

    [MaxLength(MaxMenuItems)]
    public ImmutableList<Menu> Menus { get; init; } = [];

    public string GetRevision() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(this.ToJson())));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Menus is null)
        {
            if (IsEnabled) yield return new("Menus cannot be null when enabled.", [nameof(Menus)]);
            yield break;
        }

        for (var i = 0; i < Menus.Count; i++)
        {
            var path = $"{nameof(Menus)}[{i}]";
            var menu = Menus[i];
            foreach (var error in ValidateEntry(menu, path)) yield return error;
            if (menu?.SubMenus is null) continue;
            for (var j = 0; j < menu.SubMenus.Count; j++)
                foreach (var error in ValidateEntry(menu.SubMenus[j], $"{path}.{nameof(Menu.SubMenus)}[{j}]"))
                    yield return error;
        }
    }

    private static IEnumerable<ValidationResult> ValidateEntry(object entry, string path)
    {
        if (entry is null)
        {
            yield return new("Menu entries cannot be null.", [path]);
            yield break;
        }
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(entry, new ValidationContext(entry), errors, true);
        foreach (var error in errors)
            yield return new(error.ErrorMessage, error.MemberNames.Select(member => $"{path}.{member}"));
    }

    [JsonIgnore]
    public static CustomMenuSettings DefaultValue =>
        new()
        {
            IsEnabled = true,
            Menus =
            [
                new Menu
                {
                    Title = "About",
                    Url = "/page/about",
                    Icon = "bi-star",
                    DisplayOrder = 1,
                    IsOpenInNewTab = false,
                    SubMenus = []
                }
            ]
        };
}
