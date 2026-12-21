using System.Text.RegularExpressions;
using SupportTicket.Api.Models;

namespace SupportTicket.Api.Services;

public sealed record TicketPrediction(string Category, string Priority, string Department, double Confidence);

public sealed class TicketClassifier
{
    private static readonly Dictionary<string, string[]> CategoryKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Account Access"] = ["login", "log in", "password", "sign in", "account", "locked"],
        ["Billing"] = ["charge", "charged", "invoice", "payment", "subscription", "billing"],
        ["Refund"] = ["refund", "return", "money back", "reimburse"],
        ["Technical Problem"] = ["error", "bug", "crash", "broken", "not working", "failure"],
        ["Security"] = ["hacked", "stolen", "unauthorized", "fraud", "breach", "suspicious"],
        ["Feature Request"] = ["feature", "would like", "request", "add", "support for"]
    };

    public TicketPrediction Predict(string title, string description)
    {
        var text = $"{title} {description}".ToLowerInvariant();
        var category = CategoryKeywords
            .Select(pair => new { pair.Key, Score = pair.Value.Count(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase)) })
            .OrderByDescending(item => item.Score)
            .First();

        var selectedCategory = category.Score == 0 ? "Other" : category.Key;
        var confidence = category.Score == 0 ? 0.42 : Math.Min(0.98, 0.68 + category.Score * 0.1);
        var critical = new[] { "hacked", "stolen", "unauthorized", "fraud", "breach" }.Any(text.Contains);
        var urgent = critical || new[] { "down", "blocked", "cannot", "can't", "urgent" }.Any(text.Contains);
        var priority = critical ? "Critical" : urgent ? "High" : selectedCategory is "Billing" or "Refund" ? "Medium" : "Low";
        var department = selectedCategory switch
        {
            "Security" => "Security",
            "Billing" or "Refund" => "Billing",
            "Account Access" or "Technical Problem" => "Technical Support",
            "Feature Request" => "Product",
            _ => "General Support"
        };

        return new TicketPrediction(selectedCategory, priority, department, Math.Round(confidence, 2));
    }
}
