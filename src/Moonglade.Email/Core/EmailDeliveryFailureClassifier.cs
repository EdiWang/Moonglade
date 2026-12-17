using MailKit;
using MailKit.Net.Smtp;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Moonglade.Email.Core;

public static class EmailDeliveryFailureClassifier
{
    public static bool IsPermanentFailure(Exception exception)
    {
        // In-process dispatch wraps the original handler or deserialization failure.
        for (var error = exception; error != null; error = error.InnerException)
        {
            if (error is ValidationException or JsonException) return true;
            if (error is SmtpCommandException smtp)
            {
                return smtp.StatusCode is not (
                    SmtpStatusCode.ServiceNotAvailable or
                    SmtpStatusCode.MailboxBusy or
                    SmtpStatusCode.ErrorInProcessing or
                    SmtpStatusCode.ExceededStorageAllocation or
                    SmtpStatusCode.InsufficientStorage or
                    SmtpStatusCode.TransactionFailed);
            }

            if (error is SmtpProtocolException or ServiceNotConnectedException or
                ServiceNotAuthenticatedException or TimeoutException) return false;
        }

        return false;
    }
}
