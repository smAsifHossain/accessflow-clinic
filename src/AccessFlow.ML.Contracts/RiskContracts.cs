namespace AccessFlow.ML.Contracts;

public sealed record RiskFeatureVector(
    float LeadDays,
    float PriorAppointments,
    float PriorNoShows,
    bool Confirmed,
    float AppointmentHour);

public sealed record RiskPrediction(double Probability, string Level, string ModelVersion);
public sealed record RiskModelHealth(bool Available, string ModelVersion, string Status);
