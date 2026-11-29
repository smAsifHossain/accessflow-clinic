using AccessFlow.Domain;

namespace AccessFlow.Domain.Tests;

public sealed class AppointmentTests
{
    [Fact]
    public void NewAppointmentStartsScheduledWithVersionedRiskMetadata()
    {
        var appointment = new Appointment();

        Assert.Equal(AppointmentStatus.Scheduled, appointment.Status);
        Assert.Equal("baseline-logistic-v1", appointment.RiskModelVersion);
        Assert.Equal("[]", appointment.RiskFactorsJson);
    }
}
