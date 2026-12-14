using System.ComponentModel.DataAnnotations;

namespace Moonglade.Features.Page;

public class EditPageRequest
{
    public const string SlugPattern = @"[a-z0-9][a-z0-9\-]*";

    [Required]
    [MaxLength(PageEntity.TitleMaxLength)]
    public string Title { get; set; }

    [Required]
    [RegularExpression(SlugPattern, ErrorMessage = "Use lowercase letters, numbers and hyphens. Start with a letter or number.")]
    [MaxLength(PageEntity.SlugMaxLength)]
    public string Slug { get; set; }

    [Required]
    [DataType(DataType.MultilineText)]
    [MaxLength(PageEntity.DescriptionMaxLength)]
    public string MetaDescription { get; set; }

    [DataType(DataType.MultilineText)]
    public string RawHtmlContent { get; set; }

    [DataType(DataType.MultilineText)]
    public string CssContent { get; set; }

    [Display(Name = "Hide Sidebar")]
    public bool HideSidebar { get; set; } = true;

    [Display(Name = "Publish")]
    public bool IsPublished { get; set; }
}