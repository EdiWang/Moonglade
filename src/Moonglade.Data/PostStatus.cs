using System.Text.Json.Serialization;

namespace Moonglade.Data;

[JsonConverter(typeof(JsonStringEnumConverter<PostStatus>))]
public enum PostStatus
{
    Draft = 1,
    Published = 3
}