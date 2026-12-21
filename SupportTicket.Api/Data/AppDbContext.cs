using Microsoft.EntityFrameworkCore;
using SupportTicket.Api.Models;

namespace SupportTicket.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RevokedAccessToken> RevokedAccessTokens => Set<RevokedAccessToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ModelVersion> ModelVersions => Set<ModelVersion>();
    public DbSet<EmailToken> EmailTokens => Set<EmailToken>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Ticket>().Property(t => t.Title).HasMaxLength(120).IsRequired();
        modelBuilder.Entity<Ticket>().Property(t => t.Description).HasMaxLength(4000).IsRequired();
        modelBuilder.Entity<Ticket>().HasMany(t => t.Comments).WithOne().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AppUser>().HasIndex(u => u.Email).IsUnique();
        modelBuilder.Entity<AppUser>().Property(u => u.EmailVerified).HasDefaultValue(true);
        modelBuilder.Entity<RefreshToken>().HasIndex(t => t.TokenHash).IsUnique();
        modelBuilder.Entity<RevokedAccessToken>().HasIndex(t => t.Jti).IsUnique();
        modelBuilder.Entity<ModelVersion>().HasIndex(m => new { m.ModelName, m.CreatedAt });
    }
}
