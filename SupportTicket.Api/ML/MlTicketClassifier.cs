using Microsoft.ML;

namespace SupportTicket.Api.ML;

public sealed class MlTicketClassifier(IWebHostEnvironment environment, ILogger<MlTicketClassifier> logger)
{
    private readonly MLContext mlContext = new(seed: 42);
    private readonly string modelPath = Path.Combine(environment.ContentRootPath, "ML", "category-model.zip");
    private ITransformer? model;
    public double LastAccuracy { get; private set; }
    public int LastExampleCount { get; private set; }

    public bool IsTrained => model is not null || File.Exists(modelPath);

    public ModelTrainingResult Train()
    {
        var dataPath = Path.Combine(environment.ContentRootPath, "ML", "category-training.csv");
        if (!File.Exists(dataPath)) return new(false, 0, 0, "Training data was not found.", null);
        var data = mlContext.Data.LoadFromTextFile<TicketTrainingData>(dataPath, hasHeader: true, separatorChar: ',');
        var split = mlContext.Data.TrainTestSplit(data, testFraction: .2, seed: 42);
        var pipeline = mlContext.Transforms.Conversion.MapValueToKey("Label", nameof(TicketTrainingData.Category))
            .Append(mlContext.Transforms.Text.FeaturizeText("Features", nameof(TicketTrainingData.Text)))
            .Append(mlContext.MulticlassClassification.Trainers.SdcaMaximumEntropy("Label", "Features"))
            .Append(mlContext.Transforms.Conversion.MapKeyToValue("PredictedLabel"));
        model = pipeline.Fit(split.TrainSet);
        var metrics = mlContext.MulticlassClassification.Evaluate(model.Transform(split.TestSet));
        Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
        mlContext.Model.Save(model, data.Schema, modelPath);
        var examples = (int)mlContext.Data.CreateEnumerable<TicketTrainingData>(data, reuseRowObject: false).Count();
        LastAccuracy = metrics.MicroAccuracy; LastExampleCount = examples;
        logger.LogInformation("Ticket model trained with {Examples} examples and accuracy {Accuracy}", examples, metrics.MicroAccuracy);
        return new(true, examples, metrics.MicroAccuracy, "Model trained successfully.", modelPath);
    }

    public string? Predict(string text)
    {
        try
        {
            if (model is null)
            {
                if (!File.Exists(modelPath)) return null;
                model = mlContext.Model.Load(modelPath, out _);
            }
            return mlContext.Model.CreatePredictionEngine<TicketTrainingData, TicketPrediction>(model).Predict(new TicketTrainingData { Text = text }).Category;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ML prediction failed");
            return null;
        }
    }
}
