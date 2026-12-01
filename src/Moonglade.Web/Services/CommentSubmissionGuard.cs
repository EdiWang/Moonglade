#nullable enable

using Microsoft.Extensions.Options;

namespace Moonglade.Web.Services;

public class CommentSubmissionGuard(IOptionsMonitor<CommentSubmissionGuardOptions> options)
{
    public bool ShouldReject(string? source)
    {
        var settings = options.CurrentValue;
        return settings.Enabled && settings.HoneypotEnabled && !string.IsNullOrWhiteSpace(source);
    }
}
