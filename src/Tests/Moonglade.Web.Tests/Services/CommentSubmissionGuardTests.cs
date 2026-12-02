using Microsoft.Extensions.Options;
using Moonglade.Web.Configuration;
using Moonglade.Web.Services;
using Moq;

namespace Moonglade.Web.Tests.Services;

public class CommentSubmissionGuardTests
{
    [Theory]
    [InlineData(true, true, "filled", true)]
    [InlineData(true, true, null, false)]
    [InlineData(true, true, "", false)]
    [InlineData(true, true, "  ", false)]
    [InlineData(false, true, "filled", false)]
    [InlineData(true, false, "filled", false)]
    public void ShouldReject_RequiresEnabledHoneypotAndFilledField(bool enabled, bool honeypotEnabled, string? source, bool expected)
    {
        var options = new Mock<IOptionsMonitor<CommentSubmissionGuardOptions>>();
        options.SetupGet(value => value.CurrentValue).Returns(new CommentSubmissionGuardOptions
        {
            Enabled = enabled,
            HoneypotEnabled = honeypotEnabled
        });
        var guard = new CommentSubmissionGuard(options.Object);

        Assert.Equal(expected, guard.ShouldReject(source));
    }
}
