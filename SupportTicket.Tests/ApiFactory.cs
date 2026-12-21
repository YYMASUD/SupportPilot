using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SupportTicket.Api.Services;

namespace SupportTicket.Tests;

public sealed record SentEmail(string Recipient, string Subject, string Body);

public sealed class TestEmailService : IEmailService
{
    private readonly List<SentEmail> _emails = [];
    public IReadOnlyList<SentEmail> Emails { get { lock (_emails) return _emails.ToList(); } }
    public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
    {
        lock (_emails) _emails.Add(new SentEmail(recipient, subject, body));
        return Task.CompletedTask;
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"supportpilot-tests-{Guid.NewGuid():N}.db");
    private readonly string _uploadsPath = Path.Combine(Path.GetTempPath(), $"supportpilot-uploads-{Guid.NewGuid():N}");
    public TestEmailService Emails { get; } = new();

    public ApiFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", $"Data Source={_databasePath}");
        Environment.SetEnvironmentVariable("Jwt__Key", "test-only-secret-key-that-is-long-enough-123456789");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "SupportPilot");
        Environment.SetEnvironmentVariable("Jwt__Audience", "SupportPilot.Client");
        Environment.SetEnvironmentVariable("SeedAdmin__Email", "admin@test.local");
        Environment.SetEnvironmentVariable("SeedAdmin__Password", "AdminPassword123!");
        Environment.SetEnvironmentVariable("Email__SmtpHost", "");
        Environment.SetEnvironmentVariable("Storage__UploadsPath", _uploadsPath);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(Emails);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (File.Exists(_databasePath)) File.Delete(_databasePath);
        if (Directory.Exists(_uploadsPath)) Directory.Delete(_uploadsPath, true);
    }
}
