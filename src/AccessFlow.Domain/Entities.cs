namespace AccessFlow.Domain;

public sealed class Clinic
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string TimeZoneId { get; set; } = "America/Chicago";
    public List<Location> Locations { get; set; } = [];
}

public sealed class Location
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public required string Name { get; set; }
    public required string Address { get; set; }
    public Clinic? Clinic { get; set; }
}

public sealed class Provider
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public required string Name { get; set; }
    public required string Specialty { get; set; }
    public required string Initials { get; set; }
    public string AccentColor { get; set; } = "#2a7f72";
    public Clinic? Clinic { get; set; }
}

public sealed class VisitType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public required string Name { get; set; }
    public int DurationMinutes { get; set; }
    public Clinic? Clinic { get; set; }
}

public sealed class PatientProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public string? UserId { get; set; }
    public required string FullName { get; set; }
    public required string Email { get; set; }
    public string? Phone { get; set; }
    public int PriorAppointments { get; set; }
    public int PriorNoShows { get; set; }
    public Clinic? Clinic { get; set; }
}

public sealed class Appointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProviderId { get; set; }
    public Guid VisitTypeId { get; set; }
    public Guid PatientId { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Scheduled;
    public DateTimeOffset BookedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ConfirmedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public double RiskProbability { get; set; }
    public RiskLevel RiskLevel { get; set; }
    public string RiskModelVersion { get; set; } = "baseline-logistic-v1";
    public string RiskFactorsJson { get; set; } = "[]";
    public Clinic? Clinic { get; set; }
    public Location? Location { get; set; }
    public Provider? Provider { get; set; }
    public VisitType? VisitType { get; set; }
    public PatientProfile? Patient { get; set; }
}

public sealed class WaitlistEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public Guid PatientId { get; set; }
    public Guid VisitTypeId { get; set; }
    public Guid? PreferredProviderId { get; set; }
    public DateTimeOffset EarliestAtUtc { get; set; }
    public DateTimeOffset LatestAtUtc { get; set; }
    public WaitlistStatus Status { get; set; } = WaitlistStatus.Active;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public PatientProfile? Patient { get; set; }
    public VisitType? VisitType { get; set; }
    public Provider? PreferredProvider { get; set; }
}

public sealed class SlotOffer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClinicId { get; set; }
    public Guid WaitlistEntryId { get; set; }
    public Guid SourceAppointmentId { get; set; }
    public Guid ProviderId { get; set; }
    public Guid LocationId { get; set; }
    public Guid VisitTypeId { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public string PublicToken { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public OfferStatus Status { get; set; } = OfferStatus.Pending;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RespondedAtUtc { get; set; }
    public WaitlistEntry? WaitlistEntry { get; set; }
}

public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string UserId { get; set; }
    public required string TokenHash { get; set; }
    public string Device { get; set; } = "Unknown device";
    public string IpAddress { get; set; } = "Unknown";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class DemoEmailMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Recipient { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public string? ActionToken { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
