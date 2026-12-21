namespace SupportTicket.Api.Models;

public sealed class TicketComment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string AuthorName { get; set; } = "Support Agent";
    public string Message { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AppUser
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "Agent";
    public bool EmailVerified { get; set; } = true;
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutUntil { get; set; }
}
