namespace AccessFlow.Domain;

public enum AppointmentStatus
{
    Scheduled,
    Confirmed,
    CheckedIn,
    Completed,
    Cancelled,
    NoShow
}

public enum RiskLevel
{
    Low,
    Medium,
    High
}

public enum WaitlistStatus
{
    Active,
    Offered,
    Booked,
    Expired,
    Withdrawn
}

public enum OfferStatus
{
    Pending,
    Accepted,
    Declined,
    Expired
}
