using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using SupportTicket.Api.Data;
using SupportTicket.Api.ML;
using SupportTicket.Api.Models;

namespace SupportTicket.Api.Services;

public sealed record TrainingJobStatus(string Status, ModelTrainingResult? Result);

public sealed class MlTrainingService : BackgroundService
{
    private readonly Channel<bool> _jobs = Channel.CreateUnbounded<bool>();
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MlTrainingService> _logger;
    private readonly object _sync = new();
    private TrainingJobStatus _status = new("idle", null);

    public MlTrainingService(IServiceScopeFactory scopeFactory, ILogger<MlTrainingService> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }
    public TrainingJobStatus Status { get { lock (_sync) return _status; } }
    public bool TryQueue()
    {
        lock (_sync) { if (_status.Status == "queued" || _status.Status == "running") return false; _status = new("queued", null); }
        return _jobs.Writer.TryWrite(true);
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var _ in _jobs.Reader.ReadAllAsync(stoppingToken))
        {
            lock (_sync) _status = new("running", null);
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var classifier = scope.ServiceProvider.GetRequiredService<MlTicketClassifier>();
                var result = await Task.Run(classifier.Train, stoppingToken);
                if (result.Success)
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    await db.ModelVersions.Where(m => m.ModelName == "ticket-category").ExecuteUpdateAsync(s => s.SetProperty(m => m.IsActive, false), stoppingToken);
                    db.ModelVersions.Add(new ModelVersion { ModelName = "ticket-category", ExampleCount = result.Examples, Accuracy = result.Accuracy, FilePath = result.ModelPath ?? "", IsActive = true });
                    await db.SaveChangesAsync(stoppingToken);
                }
                lock (_sync) _status = new("completed", result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background ML training failed");
                lock (_sync) _status = new("failed", new ModelTrainingResult(false, 0, 0, "Training failed.", null));
            }
        }
    }
}
