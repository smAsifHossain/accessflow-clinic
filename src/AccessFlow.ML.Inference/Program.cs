using AccessFlow.ML.Contracts;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", modelVersion = "baseline-logistic-v1" }));
app.MapPost("/predict", (RiskFeatureVector features) =>
{
    var noShowRate = features.PriorAppointments <= 0 ? 0 : features.PriorNoShows / features.PriorAppointments;
    var logit = -2.15
        + Math.Min(features.LeadDays, 60) * 0.024
        + noShowRate * 3.1
        + (features.Confirmed ? -1.05 : 0.58)
        + (features.AppointmentHour < 9 ? 0.33 : 0)
        + (features.AppointmentHour >= 16 ? 0.21 : 0);
    var probability = Math.Clamp(1d / (1d + Math.Exp(-logit)), 0.03, 0.94);
    var level = probability >= 0.55 ? "High" : probability >= 0.28 ? "Medium" : "Low";
    return Results.Ok(new RiskPrediction(Math.Round(probability, 4), level, "baseline-logistic-v1"));
});

await app.RunAsync();

public partial class Program;
