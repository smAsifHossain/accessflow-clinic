using AccessFlow.ML.Contracts;
using AccessFlow.ML.Inference;

var builder = WebApplication.CreateBuilder(args);
var configuredPath = builder.Configuration["Model:Path"];
var modelPath = string.IsNullOrWhiteSpace(configuredPath)
    ? Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "artifacts", "models", "accessflow-risk-v1.zip"))
    : Path.GetFullPath(configuredPath);
builder.Services.AddSingleton(ModelRuntime.Load(modelPath));

var app = builder.Build();

app.MapGet("/health", (ModelRuntime runtime) => Results.Ok(new RiskModelHealth(
    runtime.IsAvailable,
    runtime.ModelVersion,
    runtime.IsAvailable ? "Model artifact loaded and ready." : "Model artifact missing; train the model before starting inference.")));

app.MapPost("/predict", (RiskFeatureVector features, ModelRuntime runtime) =>
{
    if (!runtime.IsAvailable)
    {
        return Results.Problem(statusCode: 503, title: "Model unavailable", detail: "Run the training project to create the local model artifact.");
    }

    if (features.LeadDays < 0 || features.PriorAppointments < 0 || features.PriorNoShows < 0
        || features.PriorNoShows > features.PriorAppointments || features.AppointmentHour is < 0 or > 23)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["features"] = ["Prediction features are outside their valid ranges."]
        });
    }

    return Results.Ok(runtime.Predict(features));
});

await app.RunAsync();

public partial class Program;
