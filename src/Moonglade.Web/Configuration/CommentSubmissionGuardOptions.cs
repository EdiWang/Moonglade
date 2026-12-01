namespace Moonglade.Web.Configuration;

public class CommentSubmissionGuardOptions
{
    public const string SectionName = "CommentSubmissionGuard";

    public bool Enabled { get; set; } = true;

    public bool HoneypotEnabled { get; set; } = true;
}
