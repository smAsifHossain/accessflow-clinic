using AccessFlow.Application;
using AccessFlow.Domain;

namespace AccessFlow.Application.Tests;

public sealed class RiskScoringTests
{
    [Fact]
    public void PriorNoShowsAndNoConfirmationProduceHighRisk()
    {
        var booked = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var score = BaselineRiskScoringService.Score(booked, booked.AddDays(30), priorAppointments: 4, priorNoShows: 2, confirmed: false);

        Assert.Equal(RiskLevel.High, score.Level);
        Assert.True(score.Probability >= 0.55);
        Assert.Contains(score.Factors, factor => factor.Label == "Attendance history");
        Assert.Equal(BaselineRiskScoringService.Version, score.ModelVersion);
    }

    [Fact]
    public void ConfirmationLowersTheSameAppointmentsRisk()
    {
        var booked = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var starts = booked.AddDays(18);

        var unconfirmed = BaselineRiskScoringService.Score(booked, starts, 8, 1, confirmed: false);
        var confirmed = BaselineRiskScoringService.Score(booked, starts, 8, 1, confirmed: true);

        Assert.True(confirmed.Probability < unconfirmed.Probability);
        Assert.Contains(confirmed.Factors, factor => factor.Label == "Patient confirmed" && factor.Impact == "decreases");
    }

    [Fact]
    public void ProbabilityAlwaysStaysWithinPublishedBounds()
    {
        var booked = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var low = BaselineRiskScoringService.Score(booked, booked.AddHours(2), 40, 0, confirmed: true);
        var high = BaselineRiskScoringService.Score(booked, booked.AddDays(365), 10, 10, confirmed: false);

        Assert.InRange(low.Probability, 0.03, 0.94);
        Assert.InRange(high.Probability, 0.03, 0.94);
    }
}
