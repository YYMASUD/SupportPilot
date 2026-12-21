using Microsoft.EntityFrameworkCore;
using SupportTicket.Api.Data;

namespace SupportTicket.Api.Services;

public sealed class TokenCleanupService(IServiceScopeFactory scopeFactory, ILogger<TokenCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanupAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Token cleanup failed");
            }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var expiredRefresh = await db.RefreshTokens.Where(t => t.ExpiresAt <= now || t.RevokedAt != null).ExecuteDeleteAsync(cancellationToken);
        var expiredEmail = await db.EmailTokens.Where(t => t.ExpiresAt <= now || t.UsedAt != null).ExecuteDeleteAsync(cancellationToken);
        if (expiredRefresh + expiredEmail > 0) logger.LogInformation("Removed {Refresh} refresh tokens and {Email} email tokens", expiredRefresh, expiredEmail);
    }
}
