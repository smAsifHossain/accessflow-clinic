namespace AccessFlow.Contracts;

public sealed record RegisterRequest(string FullName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);
public sealed record UserResponse(string Id, string FullName, string Email, IReadOnlyList<string> Roles);
public sealed record MessageResponse(string Message);
public sealed record SessionResponse(Guid Id, string Device, string IpAddress, DateTimeOffset CreatedAtUtc, DateTimeOffset LastSeenAtUtc, bool IsCurrent);

public sealed record RiskFactorResponse(string Label, string Impact, string Detail);
public sealed record AppointmentResponse(
    Guid Id,
    string PatientName,
    string PatientEmail,
    string ProviderName,
    string ProviderInitials,
    string ProviderColor,
    string VisitType,
    string LocationName,
    DateTimeOffset StartsAtUtc,
    DateTimeOffset EndsAtUtc,
    string Status,
    double RiskProbability,
    string RiskLevel,
    string ModelVersion,
    IReadOnlyList<RiskFactorResponse> RiskFactors);

public sealed record DashboardMetricsResponse(
    int AppointmentsToday,
    int HighRiskToday,
    int ActiveWaitlist,
    int RecoveredSlotsThisMonth,
    double ExpectedAttendanceRate,
    int PendingOffers);

public sealed record DashboardResponse(
    string ClinicName,
    DateTimeOffset GeneratedAtUtc,
    DashboardMetricsResponse Metrics,
    IReadOnlyList<AppointmentResponse> Appointments,
    IReadOnlyList<WaitlistResponse> Waitlist,
    IReadOnlyList<OfferResponse> Offers);

public sealed record ProviderResponse(Guid Id, string Name, string Specialty, string Initials, string AccentColor);
public sealed record VisitTypeResponse(Guid Id, string Name, int DurationMinutes);
public sealed record CreateAppointmentRequest(Guid ProviderId, Guid VisitTypeId, DateTimeOffset StartsAtUtc, string PatientName, string PatientEmail, string? PatientPhone);
public sealed record CancelAppointmentRequest(string Reason);
public sealed record RescheduleAppointmentRequest(DateTimeOffset StartsAtUtc);
public sealed record CreateWaitlistRequest(string PatientName, string PatientEmail, string? PatientPhone, Guid VisitTypeId, Guid? PreferredProviderId, DateTimeOffset EarliestAtUtc, DateTimeOffset LatestAtUtc);
public sealed record WaitlistResponse(Guid Id, string PatientName, string VisitType, string? PreferredProvider, DateTimeOffset EarliestAtUtc, DateTimeOffset LatestAtUtc, string Status, DateTimeOffset CreatedAtUtc);
public sealed record OfferResponse(Guid Id, string PatientName, string ProviderName, string VisitType, DateTimeOffset StartsAtUtc, DateTimeOffset ExpiresAtUtc, string Status, string PublicToken);
public sealed record DemoEmailResponse(Guid Id, string Recipient, string Subject, string Body, string? ActionToken, DateTimeOffset CreatedAtUtc);
public sealed record HealthResponse(string Status, string Version, DateTimeOffset TimeUtc);
public sealed record ModelStatusResponse(bool Available, string ModelVersion, string ServingMode, string Detail);
