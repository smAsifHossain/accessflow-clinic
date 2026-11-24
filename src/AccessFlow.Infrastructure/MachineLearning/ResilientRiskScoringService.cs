using System.Net.Http.Json;
using System.Text.Json;
using AccessFlow.Application;
using AccessFlow.Domain;
using AccessFlow.ML.Contracts;
using Microsoft.Extensions.Logging;

namespace AccessFlow.Infrastructure.MachineLearning;

public sealed partial class ResilientRiskScoringService(
    HttpClient httpClient,
    ILogger<ResilientRiskScoringService> logger) : IRiskScoringService, IModelStatusService
{
    public async ValueTask<RiskScore> ScoreAsync(
        DateTimeOffset bookedAtUtc,
        DateTimeOffset startsAtUtc,
        int priorAppointments,
        int priorNoShows,
        bool confirmed,
        CancellationToken cancellationToken = default)
    {
        var fallback = BaselineRiskScoringService.Score(bookedAtUtc, startsAtUtc, priorAppointments, priorNoShows, confirmed);
        var features = new RiskFeatureVector(
            (float)Math.Max(0, (startsAtUtc - bookedAtUtc).TotalDays),
            priorAppointments,
            priorNoShows,
            confirmed,
            startsAtUtc.Hour);

        try
        {
            using var response = await httpClient.PostAsJsonAsync("predict", features, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogInferenceStatus(response.StatusCode, fallback.ModelVersion);
                return fallback;
            }

            var prediction = await response.Content.ReadFromJsonAsync<RiskPrediction>(cancellationToken);
            if (prediction is null || prediction.Probability is < 0 or > 1
                || !Enum.TryParse<RiskLevel>(prediction.Level, ignoreCase: true, out var level))
            {
                LogInvalidPayload(fallback.ModelVersion);
                return fallback;
            }

            return fallback with
            {
                Probability = Math.Round(prediction.Probability, 4),
                Level = level,
                ModelVersion = prediction.ModelVersion
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            LogInferenceUnavailable(fallback.ModelVersion, exception.Message);
            return fallback;
        }
    }

    public async ValueTask<ModelRuntimeStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var health = await httpClient.GetFromJsonAsync<RiskModelHealth>("health", cancellationToken);
            if (health?.Available == true)
            {
                return new(true, health.ModelVersion, "Dedicated .NET inference service", health.Status);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            LogHealthProbeFailure(exception.Message);
        }

        return new(false, BaselineRiskScoringService.Version, "In-process deterministic fallback", "Inference service unavailable; predictions remain operational.");
    }

    [LoggerMessage(1001, LogLevel.Warning, "ML inference returned {StatusCode}; using {FallbackVersion}")]
    private partial void LogInferenceStatus(System.Net.HttpStatusCode statusCode, string fallbackVersion);

    [LoggerMessage(1002, LogLevel.Warning, "ML inference returned an invalid payload; using {FallbackVersion}")]
    private partial void LogInvalidPayload(string fallbackVersion);

    [LoggerMessage(1003, LogLevel.Information, "ML inference unavailable; using {FallbackVersion}: {Reason}")]
    private partial void LogInferenceUnavailable(string fallbackVersion, string reason);

    [LoggerMessage(1004, LogLevel.Debug, "ML health probe failed: {Reason}")]
    private partial void LogHealthProbeFailure(string reason);
}
