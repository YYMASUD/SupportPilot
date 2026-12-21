using System.Security.Claims;
using SupportTicket.Api.Data;
using SupportTicket.Api.Models;

namespace SupportTicket.Api.Services;

public sealed class AuditService(AppDbContext db)
{
    public async Task WriteAsync(ClaimsPrincipal principal, string action, string entityType, int? entityId = null, string? details = null)
    {
        int? userId = int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        db.AuditLogs.Add(new AuditLog { UserId = userId, Action = action, EntityType = entityType, EntityId = entityId, Details = details });
        await db.SaveChangesAsync();
    }
}
