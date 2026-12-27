using MailKit.Net.Smtp;
using Moonglade.Email.Core;

namespace Moonglade.Email.Tests.Delivery;

public class EmailDeliveryFailureClassifierTests
{
    [Theory]
    [InlineData(SmtpStatusCode.MailboxUnavailable, true)]
    [InlineData(SmtpStatusCode.AuthenticationRequired, true)]
    [InlineData(SmtpStatusCode.ServiceNotAvailable, false)]
    [InlineData(SmtpStatusCode.MailboxBusy, false)]
    [InlineData(SmtpStatusCode.ErrorInProcessing, false)]
    [InlineData(SmtpStatusCode.ExceededStorageAllocation, false)]
    [InlineData(SmtpStatusCode.InsufficientStorage, false)]
    [InlineData(SmtpStatusCode.TransactionFailed, false)]
    public void IsPermanentFailure_UsesWrappedSmtpStatus(SmtpStatusCode statusCode, bool expected)
    {
        var exception = new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, statusCode, "SMTP command failed");

        Assert.Equal(expected, EmailDeliveryFailureClassifier.IsPermanentFailure(exception));
        Assert.Equal(expected, EmailDeliveryFailureClassifier.IsPermanentFailure(new Exception("Dispatch failed", exception)));
    }

    [Fact]
    public void IsPermanentFailure_UnknownErrorAllowsRetry()
    {
        Assert.False(EmailDeliveryFailureClassifier.IsPermanentFailure(new InvalidOperationException()));
    }
}
