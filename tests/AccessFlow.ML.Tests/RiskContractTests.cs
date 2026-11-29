using AccessFlow.ML.Contracts;

namespace AccessFlow.ML.Tests;

public sealed class RiskContractTests
{
    [Fact]
    public void FeatureContractRetainsServingInputs()
    {
        var features = new RiskFeatureVector(14, 8, 1, Confirmed: true, AppointmentHour: 10);

        Assert.Equal(14, features.LeadDays);
        Assert.True(features.Confirmed);
        Assert.InRange(features.PriorNoShows / features.PriorAppointments, 0, 1);
    }
}
