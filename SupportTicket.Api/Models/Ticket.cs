using System.ComponentModel.DataAnnotations;

namespace SupportTicket.Api.Models;

public enum TicketStatus { New, InProgress, WaitingForCustomer, Resolved, Closed }

public sealed class Ticket
{
    public int Id { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Description { get; set; } = "";
    public string Category { get; set; } = "Other";
    public string Priority { get; set; } = "Medium";
    public string Department { get; set; } = "General Support";
    public double Confidence { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.New;
    public int? CustomerId { get; set; }
    public int? AssignedAgentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public List<TicketComment> Comments { get; set; } = [];
}

public sealed record CreateTicketRequest(string Title, string Description);
public sealed record UpdateStatusRequest(TicketStatus Status);
public sealed record AddCommentRequest(string Message);
public sealed record AssignTicketRequest(int? AgentId);
public sealed record UpdateUserRoleRequest(string Role);
public sealed record CorrectPredictionRequest(string Category, string Priority, string Department);
public sealed record RegisterRequest(string Name, string Email, string Password, string Role = "Agent");
public sealed record LoginRequest(string Email, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record PasswordResetRequest(string Email);
public sealed record PasswordResetConfirmRequest(string Token, string NewPassword);
public sealed record VerifyEmailRequest(string Token);
