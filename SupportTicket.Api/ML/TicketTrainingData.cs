using Microsoft.ML.Data;

namespace SupportTicket.Api.ML;

public sealed class TicketTrainingData
{
    [LoadColumn(0)] public string Text { get; set; } = "";
    [LoadColumn(1)] public string Category { get; set; } = "";
}

public sealed class TicketPrediction
{
    [ColumnName("PredictedLabel")] public string Category { get; set; } = "";
    public float[] Score { get; set; } = [];
}

public sealed record ModelTrainingResult(bool Success, int Examples, double Accuracy, string Message, string? ModelPath);
