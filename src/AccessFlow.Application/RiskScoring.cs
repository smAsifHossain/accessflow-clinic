using AccessFlow.Domain;

namespace AccessFlow.Application;

public sealed record RiskFactor(string Label, string Impact, string Detail);

public sealed record RiskScore(double Probability, RiskLevel Level, string ModelVersion, IReadOnlyList<RiskFactor> Factors);

public interface IRiskScoringService
{
    ValueTask<RiskScore> ScoreAsync(
        DateTimeOffset bookedAtUtc,
        DateTimeOffset startsAtUtc,
        int priorAppointments,
        int priorNoShows,
        bool confirmed,
        CancellationToken cancellationToken = default);
}

public sealed record ModelRuntimeStatus(bool Available, string ModelVersion, string ServingMode, string Detail);

public interface IModelStatusService
{
    ValueTask<ModelRuntimeStatus> GetStatusAsync(CancellationToken cancellationToken = default);
}

public sealed class BaselineRiskScoringService : IRiskScoringService
{
    public const string Version = "baseline-logistic-v1";

    public static RiskScore Score(DateTimeOffset bookedAtUtc, DateTimeOffset startsAtUtc, int priorAppointments, int priorNoShows, bool confirmed)
    {
        var leadDays = Math.Max(0, (startsAtUtc - bookedAtUtc).TotalDays);
        var noShowRate = priorAppointments == 0 ? 0 : (double)priorNoShows / priorAppointments;
        var localHour = startsAtUtc.Hour;

        var logit = -2.15;
        logit += Math.Min(leadDays, 60) * 0.024;
        logit += noShowRate * 3.1;
        logit += confirmed ? -1.05 : 0.58;
        logit += localHour < 9 ? 0.33 : 0;
        logit += localHour >= 16 ? 0.21 : 0;

        var probability = 1d / (1d + Math.Exp(-logit));
        probability = Math.Clamp(probability, 0.03, 0.94);
        var level = probability >= 0.55 ? RiskLevel.High : probability >= 0.28 ? RiskLevel.Medium : RiskLevel.Low;
        var factors = new List<RiskFactor>();

        if (priorNoShows > 0)
        {
            factors.Add(new("Attendance history", "increases", $"{priorNoShows} no-show{(priorNoShows == 1 ? string.Empty : "s")} across {priorAppointments} prior visits"));
        }

        if (!confirmed)
        {
            factors.Add(new("Not yet confirmed", "increases", "The patient has not confirmed this appointment"));
        }
        else
        {
            factors.Add(new("Patient confirmed", "decreases", "Confirmation is associated with better attendance"));
        }

        if (leadDays >= 14)
        {
            factors.Add(new("Long booking lead", "increases", $"Booked {Math.Round(leadDays)} days ahead"));
        }

        if (localHour < 9)
        {
            factors.Add(new("Early appointment", "increases", "The visit starts before 9 AM"));
        }

        if (factors.Count == 0)
        {
            factors.Add(new("Stable booking profile", "decreases", "No major attendance risk signals detected"));
        }

        return new(Math.Round(probability, 4), level, Version, factors);
    }

    public ValueTask<RiskScore> ScoreAsync(
        DateTimeOffset bookedAtUtc,
        DateTimeOffset startsAtUtc,
        int priorAppointments,
        int priorNoShows,
        bool confirmed,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Score(bookedAtUtc, startsAtUtc, priorAppointments, priorNoShows, confirmed));
    }
}
