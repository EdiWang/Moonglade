using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Moonglade.Features.Post;

[JsonConverter(typeof(JsonStringEnumConverter<PostSaveAction>))]
public enum PostSaveAction { Save, Publish, Schedule }

public sealed class InvalidScheduleTimeException : Exception;

public class PostEditModel
{
    public Guid PostId { get; set; } = Guid.Empty;

    [Required]
    [MaxLength(128)]
    public string Title { get; set; }

    [Required]
    [RegularExpression(@"[a-z0-9\-]+")]
    [MaxLength(128)]
    public string Slug { get; set; }

    [Display(Name = "Author")]
    [MaxLength(64)]
    public string Author { get; set; }

    public int[] SelectedCatIds { get; set; }

    [Required]
    [Display(Name = "Enable Comment")]
    public bool EnableComment { get; set; }

    [Required]
    [DataType(DataType.MultilineText)]
    public string EditorContent { get; set; }

    [EnumDataType(typeof(PostStatus))]
    public PostStatus PostStatus { get; set; }

    [EnumDataType(typeof(PostSaveAction))]
    public PostSaveAction Action { get; set; }

    [Required]
    [RegularExpression("^(html|markdown)$")]
    public string ContentType { get; set; }

    [Required]
    [Display(Name = "Featured")]
    public bool Featured { get; set; }

    [Display(Name = "Include in feed and sitemap")]
    public bool FeedIncluded { get; set; }

    [Display(Name = "Tags")]
    [MaxLength(128)]
    public string Tags { get; set; }

    [Required]
    [RegularExpression("^[a-z]{2}-[a-zA-Z]{2,4}$")]
    public string LanguageCode { get; set; }

    [Required]
    [DataType(DataType.MultilineText)]
    [MaxLength(1024)]
    public string Abstract { get; set; }

    [MaxLength(256)]
    [Display(Name = "Keywords (split by comma ',')")]
    public string Keywords { get; set; }

    [Display(Name = "Scheduled Publish Time")]
    public DateTime? ScheduledPublishTimeUtc { get; set; }

    [Display(Name = "Mark as outdated")]
    public bool IsOutdated { get; set; }

    [Display(Name = "Contains AI-assisted content")]
    public bool ContainsAiAssistedContent { get; set; }

}
