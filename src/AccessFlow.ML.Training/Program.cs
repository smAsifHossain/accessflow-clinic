using System.Globalization;
using System.Text.Json;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.LightGbm;

var ml = new MLContext(seed: 42);
var rows = GenerateSyntheticAppointments(8_000, seed: 42);
var data = ml.Data.LoadFromEnumerable(rows);
var split = ml.Data.TrainTestSplit(data, testFraction: 0.2, seed: 42);

var features = ml.Transforms.Concatenate(
    "Features",
    nameof(TrainingRow.LeadDays),
    nameof(TrainingRow.PriorAppointments),
    nameof(TrainingRow.PriorNoShows),
    nameof(TrainingRow.Confirmed),
    nameof(TrainingRow.AppointmentHour));

var candidates = new Dictionary<string, IEstimator<ITransformer>>
{
    ["sdca-logistic-v1"] = features.Append(ml.BinaryClassification.Trainers.SdcaLogisticRegression(
        labelColumnName: nameof(TrainingRow.Label),
        featureColumnName: "Features")),
    ["lightgbm-v1"] = features.Append(ml.BinaryClassification.Trainers.LightGbm(new LightGbmBinaryTrainer.Options
    {
        LabelColumnName = nameof(TrainingRow.Label),
        FeatureColumnName = "Features",
        NumberOfIterations = 120,
        NumberOfLeaves = 20,
        LearningRate = 0.06
    }))
};

var evaluations = candidates.Select(candidate =>
{
    var model = candidate.Value.Fit(split.TrainSet);
    var metrics = ml.BinaryClassification.Evaluate(
        model.Transform(split.TestSet),
        labelColumnName: nameof(TrainingRow.Label));
    return new CandidateResult(candidate.Key, model, metrics);
}).ToList();

var selected = evaluations.OrderByDescending(x => x.Metrics.AreaUnderPrecisionRecallCurve).First();
var outputDirectory = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("artifacts", "models"));
Directory.CreateDirectory(outputDirectory);
var modelPath = Path.Combine(outputDirectory, "accessflow-risk-v1.zip");
ml.Model.Save(selected.Model, split.TrainSet.Schema, modelPath);

var report = new TrainingReport(
    selected.Name,
    rows.Count,
    DateTimeOffset.UtcNow,
    evaluations.Select(x => new CandidateMetrics(
        x.Name,
        Math.Round(x.Metrics.AreaUnderRocCurve, 4),
        Math.Round(x.Metrics.AreaUnderPrecisionRecallCurve, 4),
        Math.Round(x.Metrics.F1Score, 4),
        Math.Round(x.Metrics.PositivePrecision, 4),
        Math.Round(x.Metrics.PositiveRecall, 4))).ToList());
var reportPath = Path.Combine(outputDirectory, "metrics.json");
await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine(string.Create(
    CultureInfo.InvariantCulture,
    $"Selected {selected.Name}; AUPRC={selected.Metrics.AreaUnderPrecisionRecallCurve:F4}; artifact={modelPath}"));

static List<TrainingRow> GenerateSyntheticAppointments(int count, int seed)
{
    var random = new Random(seed);
    var rows = new List<TrainingRow>(count);
    for (var index = 0; index < count; index++)
    {
        var leadDays = (float)(random.NextDouble() * 60);
        var priorAppointments = random.Next(0, 31);
        var priorNoShows = priorAppointments == 0 ? 0 : random.Next(0, Math.Min(priorAppointments, 6) + 1);
        var confirmed = random.NextDouble() > 0.37;
        var hour = random.Next(7, 19);
        var noShowRate = priorAppointments == 0 ? 0 : (double)priorNoShows / priorAppointments;
        var logit = -2.15 + leadDays * 0.024 + noShowRate * 3.1 + (confirmed ? -1.05 : 0.58)
            + (hour < 9 ? 0.33 : 0) + (hour >= 16 ? 0.21 : 0);
        var probability = Math.Clamp(1d / (1d + Math.Exp(-logit)), 0.03, 0.94);
        rows.Add(new TrainingRow
        {
            LeadDays = leadDays,
            PriorAppointments = priorAppointments,
            PriorNoShows = priorNoShows,
            Confirmed = confirmed ? 1 : 0,
            AppointmentHour = hour,
            Label = random.NextDouble() < probability
        });
    }
    return rows;
}

internal sealed class TrainingRow
{
    public float LeadDays { get; init; }
    public float PriorAppointments { get; init; }
    public float PriorNoShows { get; init; }
    public float Confirmed { get; init; }
    public float AppointmentHour { get; init; }
    public bool Label { get; init; }
}

internal sealed record CandidateResult(string Name, ITransformer Model, CalibratedBinaryClassificationMetrics Metrics);
internal sealed record CandidateMetrics(string Name, double Auroc, double Auprc, double F1, double Precision, double Recall);
internal sealed record TrainingReport(string SelectedModel, int TrainingRows, DateTimeOffset TrainedAtUtc, IReadOnlyList<CandidateMetrics> Candidates);
