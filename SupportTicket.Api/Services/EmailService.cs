using System.Net;
using System.Net.Mail;

namespace SupportTicket.Api.Services;

public interface IEmailService
{
    Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default);
}

public sealed class LoggingEmailService(ILogger<LoggingEmailService> logger) : IEmailService
{
    public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Email queued for {Recipient}: {Subject}. Body: {Body}", recipient, subject, body);
        return Task.CompletedTask;
    }
}

public sealed class SmtpEmailService(IConfiguration configuration, ILogger<SmtpEmailService> logger) : IEmailService
{
    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
    {
        var host = configuration["Email:SmtpHost"] ?? throw new InvalidOperationException("Email:SmtpHost is not configured.");
        var port = configuration.GetValue("Email:SmtpPort", 587);
        var from = configuration["Email:From"] ?? "no-reply@supportpilot.local";
        using var message = new MailMessage(from, recipient, subject, body);
        using var client = new SmtpClient(host, port)
        {
            EnableSsl = configuration.GetValue("Email:UseSsl", true),
            Credentials = string.IsNullOrWhiteSpace(configuration["Email:Username"])
                ? null
                : new NetworkCredential(configuration["Email:Username"], configuration["Email:Password"] ?? "")
        };
        await client.SendMailAsync(message, cancellationToken);
        logger.LogInformation("Email sent to {Recipient}: {Subject}", recipient, subject);
    }
}
