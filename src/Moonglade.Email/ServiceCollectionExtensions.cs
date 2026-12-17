using Edi.TemplateEmail;
using Edi.TemplateEmail.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Moonglade.Email.Core;
using System.Xml.Serialization;

namespace Moonglade.Email;

public static class ServiceCollectionExtensions
{
    public static EmailCapabilityStatus AddMoongladeEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        EmailServiceOptions options;
        EmailCapabilityStatus status;
        try
        {
            options = configuration.GetSection("Email").Get<EmailServiceOptions>() ?? new EmailServiceOptions();
            status = new EmailCapabilityStatusEvaluator(new EmailServiceOptionsValidator()).Evaluate(options);
        }
        catch (InvalidOperationException ex) when (ex.InnerException is ArgumentException or FormatException or OverflowException)
        {
            // Binding errors can include raw configuration values. Report only the expected types.
            options = new EmailServiceOptions();
            status = new(EmailCapabilityState.Invalid,
                ["Email:SmtpPort must be an integer. Email:Enabled and Email:EnableSsl must be true or false."]);
        }

        services.AddSingleton(Options.Create(options));
        services.AddSingleton(status);
        services.AddHostedService<EmailCapabilityStatusReporter>();

        services.AddSingleton<IEmailHelper>(_ => new EmailHelper(LoadMailConfiguration()));

        services.AddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<EmailServiceOptions>>().Value;
            var smtpSettings = new SmtpSettings(opts.SmtpServer, opts.SmtpUserName, opts.SmtpPassword, opts.SmtpPort)
            {
                SocketOptions = opts.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect :
                    opts.EnableSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto
            };
            return new EmailSettings
            {
                FromAddress = opts.EffectiveSmtpSenderAddress,
                SenderAddress = opts.EffectiveSmtpSenderAddress,
                SmtpSettings = smtpSettings
            };
        });

        services.AddSingleton<MessageBuilder>();
        services.AddSingleton<IEmailDispatcher, SmtpEmailSender>();

        return status;
    }

    private static MailConfiguration LoadMailConfiguration()
    {
        var configSource = Path.Join(AppContext.BaseDirectory, "mailConfiguration.xml");
        if (!File.Exists(configSource))
        {
            configSource = Path.Join(AppContext.BaseDirectory, "Moonglade.Email", "mailConfiguration.xml");
        }

        if (!File.Exists(configSource))
        {
            throw new FileNotFoundException("Configuration file for EmailHelper is not present.", configSource);
        }

        var serializer = new XmlSerializer(typeof(MailConfiguration));
        using var stream = File.Open(configSource, FileMode.Open, FileAccess.Read, FileShare.Read);

        return serializer.Deserialize(stream) as MailConfiguration
            ?? throw new InvalidOperationException("Configuration file for EmailHelper is invalid.");
    }
}
