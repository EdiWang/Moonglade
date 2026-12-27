using System.ComponentModel.DataAnnotations;

namespace Moonglade.Web.Models;

public sealed class PostPreviewInput
{
    [Required]
    [RegularExpression("^(html|markdown)$")]
    public string ContentType { get; set; }

    public string EditorContent { get; set; }

    [MaxLength(128)]
    public string Title { get; set; }

    [MaxLength(64)]
    public string Author { get; set; }

    [MaxLength(16)]
    public string LanguageCode { get; set; }

    public bool Featured { get; set; }
    public bool IsOutdated { get; set; }
    public bool ContainsAiAssistedContent { get; set; }
    public string[] Categories { get; set; } = [];
    public string[] Tags { get; set; } = [];
}
