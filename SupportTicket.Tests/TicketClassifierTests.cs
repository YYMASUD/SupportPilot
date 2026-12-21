using SupportTicket.Api.Services;
using Xunit;

namespace SupportTicket.Tests;

public sealed class TicketClassifierTests
{
    private readonly TicketClassifier _classifier = new();

    [Fact]
    public void SecurityText_IsClassifiedAsSecurity()
    {
        var result = _classifier.Predict("Account hacked", "Someone made unauthorized payments and fraud.");
        Assert.Equal("Security", result.Category);
        Assert.Equal("Critical", result.Priority);
        Assert.Equal("Security", result.Department);
    }

    [Fact]
    public void BillingText_IsClassifiedAsBilling()
    {
        var result = _classifier.Predict("Charged twice", "My invoice shows a duplicate payment.");
        Assert.Equal("Billing", result.Category);
        Assert.Equal("Billing", result.Department);
    }

    [Fact]
    public void UnknownText_UsesFallback()
    {
        var result = _classifier.Predict("Hello", "I need some information.");
        Assert.Equal("Other", result.Category);
        Assert.Equal("General Support", result.Department);
    }
}
