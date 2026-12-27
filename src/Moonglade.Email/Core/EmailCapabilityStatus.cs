using Moonglade.Configuration;

namespace Moonglade.Email.Core;

public enum EmailCapabilityState
{
    Available,
    NotConfigured,
    Invalid,
    Disabled
}

public sealed class EmailCapabilityStatus
{
    internal EmailCapabilityStatus(
        EmailCapabilityState state,
        IEnumerable<string> validationErrors)
    {
        State = state;
        ValidationErrors = Array.AsReadOnly(validationErrors.ToArray());
    }

    public EmailCapabilityState State { get; }

    public IReadOnlyList<string> ValidationErrors { get; }

    public bool IsAvailable => State == EmailCapabilityState.Available;

    internal bool CanEnqueue(NotificationSettings settings) =>
        IsAvailable && settings.EnableEmailSending && !string.IsNullOrWhiteSpace(settings.EmailDisplayName);
}

public sealed class EmailCapabilityStatusEvaluator(
    EmailServiceOptionsValidator serviceOptionsValidator)
{
    public EmailCapabilityStatus Evaluate(EmailServiceOptions serviceOptions)
    {
        ArgumentNullException.ThrowIfNull(serviceOptions);

        var serviceIssues = serviceOptionsValidator.GetIssues(serviceOptions);
        var validationErrors = serviceIssues
            .Where(issue => issue.Kind == EmailServiceConfigurationIssueKind.Invalid)
            .Select(issue => issue.Message)
            .ToList();

        if (validationErrors.Count > 0)
        {
            return new(EmailCapabilityState.Invalid, validationErrors);
        }

        if (serviceIssues.Any(issue => issue.Kind == EmailServiceConfigurationIssueKind.Missing))
        {
            return new(EmailCapabilityState.NotConfigured, []);
        }

        if (!serviceOptions.Enabled)
        {
            return new(EmailCapabilityState.Disabled, []);
        }

        return new(EmailCapabilityState.Available, []);
    }
}
