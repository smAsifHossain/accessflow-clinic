using System.Text.Json;
using AccessFlow.ML.Contracts;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace AccessFlow.ML.Inference;

internal sealed class ModelRuntime
{
    private readonly object _predictionLock = new();
    private readonly MLContext _mlContext;
    private readonly ITransformer? _model;

    private ModelRuntime(MLContext mlContext, ITransformer? model, string modelVersion)
    {
        _mlContext = mlContext;
        _model = model;
        ModelVersion = modelVersion;
    }

    internal bool IsAvailable => _model is not null;
    internal string ModelVersion { get; }

    internal static ModelRuntime Load(string modelPath)
    {
        var mlContext = new MLContext(seed: 42);
        if (!File.Exists(modelPath))
        {
            return new(mlContext, null, "unavailable");
        }

        var model = mlContext.Model.Load(modelPath, out _);
        var metricsPath = Path.Combine(Path.GetDirectoryName(modelPath)!, "metrics.json");
        var modelVersion = ReadSelectedModel(metricsPath) ?? "lightgbm-v1";
        return new(mlContext, model, modelVersion);
    }

    internal RiskPrediction Predict(RiskFeatureVector features)
    {
        if (_model is null) throw new InvalidOperationException("The model artifact is not loaded.");

        lock (_predictionLock)
        {
            var input = _mlContext.Data.LoadFromEnumerable([new ModelInput
            {
                LeadDays = features.LeadDays,
                PriorAppointments = features.PriorAppointments,
                PriorNoShows = features.PriorNoShows,
                Confirmed = features.Confirmed ? 1 : 0,
                AppointmentHour = features.AppointmentHour
            }]);
            var transformed = _model.Transform(input);
            var output = _mlContext.Data.CreateEnumerable<PredictionOutput>(transformed, reuseRowObject: false).Single();
            var probability = Math.Clamp(output.Probability, 0, 1);
            var level = probability >= 0.55 ? "High" : probability >= 0.28 ? "Medium" : "Low";
            return new(Math.Round(probability, 4), level, ModelVersion);
        }
    }

    private static string? ReadSelectedModel(string metricsPath)
    {
        if (!File.Exists(metricsPath)) return null;
        using var document = JsonDocument.Parse(File.ReadAllText(metricsPath));
        return document.RootElement.TryGetProperty("SelectedModel", out var property) ? property.GetString() : null;
    }

    private sealed class PredictionOutput
    {
        [ColumnName("Probability")]
        public float Probability { get; init; }
    }

    private sealed class ModelInput
    {
        public float LeadDays { get; init; }
        public float PriorAppointments { get; init; }
        public float PriorNoShows { get; init; }
        public float Confirmed { get; init; }
        public float AppointmentHour { get; init; }
    }
}
