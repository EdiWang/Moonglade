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
            if (TryClassify(error, out var kind)) return kind == EmailDeliveryFailureKind.Permanent;
        }

        return false;
    }

    public static bool TryClassify(Exception exception, out EmailDeliveryFailureKind kind)
    {
        switch (exception)
        {
            case SmtpCommandException smtpCommandException:
                kind = ClassifySmtpCommandException(smtpCommandException);
                return true;

            case SmtpProtocolException:
            case ServiceNotConnectedException:
            case ServiceNotAuthenticatedException:
                kind = EmailDeliveryFailureKind.Transient;
                return true;

            case TimeoutException:
                kind = EmailDeliveryFailureKind.Transient;
                return true;

            default:
                kind = EmailDeliveryFailureKind.Transient;
                return false;
        }
    }

    private static EmailDeliveryFailureKind ClassifySmtpCommandException(SmtpCommandException exception)
    {
        return exception.StatusCode switch
        {
            SmtpStatusCode.ServiceNotAvailable or
            SmtpStatusCode.MailboxBusy or
            SmtpStatusCode.ErrorInProcessing or
            SmtpStatusCode.ExceededStorageAllocation or
            SmtpStatusCode.InsufficientStorage or
            SmtpStatusCode.TransactionFailed => EmailDeliveryFailureKind.Transient,
            _ => EmailDeliveryFailureKind.Permanent
        };
    }
}
