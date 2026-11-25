using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AccessFlow.Application;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AccessFlow.Infrastructure.Persistence;

public static class DemoDataSeeder
{
    public const string AdminEmail = "admin@accessflow.local";
    public const string SchedulerEmail = "scheduler@accessflow.local";
    public const string ClinicianEmail = "clinician@accessflow.local";
    public const string PatientEmail = "patient@accessflow.local";
    public const string DemoPassword = "AccessFlow!2026";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccessFlowDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var scorer = scope.ServiceProvider.GetRequiredService<IRiskScoringService>();

        foreach (var role in new[] { "Administrator", "Scheduler", "Clinician", "Patient" })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                EnsureSucceeded(await roleManager.CreateAsync(new IdentityRole(role)), $"create role {role}");
            }
        }

        var admin = await EnsureUserAsync(userManager, "Avery Morgan", AdminEmail, "Administrator", "Scheduler");
        _ = await EnsureUserAsync(userManager, "Jamie Patel", SchedulerEmail, "Scheduler");
        _ = await EnsureUserAsync(userManager, "Dr. Riley Thompson", ClinicianEmail, "Clinician");
        var patientUser = await EnsureUserAsync(userManager, "Jordan Lee", PatientEmail, "Patient");

        if (await db.Clinics.AnyAsync()) return;

        var clinic = new Clinic { Name = "Northstar Community Clinic", TimeZoneId = "America/Chicago" };
        var locations = new[]
        {
            new Location { Clinic = clinic, Name = "Oak Street Center", Address = "2400 Oak Street, Chicago, IL" },
            new Location { Clinic = clinic, Name = "Lakeside Access Hub", Address = "810 Lakeshore Avenue, Chicago, IL" }
        };
        var providers = new[]
        {
            new Provider { Clinic = clinic, Name = "Dr. Maya Chen", Specialty = "Family medicine", Initials = "MC", AccentColor = "#0d766e" },
            new Provider { Clinic = clinic, Name = "Dr. Theo Brooks", Specialty = "Behavioral health", Initials = "TB", AccentColor = "#b45b3e" },
            new Provider { Clinic = clinic, Name = "Nina Alvarez, NP", Specialty = "Primary care", Initials = "NA", AccentColor = "#5367a5" },
            new Provider { Clinic = clinic, Name = "Dr. Samir Okafor", Specialty = "Internal medicine", Initials = "SO", AccentColor = "#8b6f47" },
            new Provider { Clinic = clinic, Name = "Lena Park, PA-C", Specialty = "Same-day care", Initials = "LP", AccentColor = "#7c5d91" }
        };
        var visitTypes = new[]
        {
            new VisitType { Clinic = clinic, Name = "New patient visit", DurationMinutes = 45 },
            new VisitType { Clinic = clinic, Name = "Follow-up", DurationMinutes = 30 },
            new VisitType { Clinic = clinic, Name = "Behavioral health", DurationMinutes = 50 },
            new VisitType { Clinic = clinic, Name = "Annual wellness", DurationMinutes = 60 },
            new VisitType { Clinic = clinic, Name = "Same-day visit", DurationMinutes = 20 }
        };
        var patients = new[]
        {
            Patient(clinic, "Jordan Lee", PatientEmail, "(312) 555-0142", 9, 2, patientUser.Id),
            Patient(clinic, "Elena Garcia", "elena@example.test", "(312) 555-0118", 6, 0),
            Patient(clinic, "Marcus Reed", "marcus@example.test", "(773) 555-0161", 4, 2),
            Patient(clinic, "Priya Shah", "priya@example.test", "(872) 555-0127", 12, 1),
            Patient(clinic, "Owen Wright", "owen@example.test", "(312) 555-0199", 2, 0),
            Patient(clinic, "Fatima Noor", "fatima@example.test", "(773) 555-0104", 7, 1),
            Patient(clinic, "Noah Williams", "noah@example.test", "(312) 555-0107", 10, 0),
            Patient(clinic, "Camila Torres", "camila@example.test", "(872) 555-0148", 3, 1),
            Patient(clinic, "Ethan Kim", "ethan@example.test", "(773) 555-0184", 8, 0),
            Patient(clinic, "Amina Yusuf", "amina@example.test", "(312) 555-0173", 5, 2),
            Patient(clinic, "Lucas Martin", "lucas@example.test", "(872) 555-0111", 15, 1),
            Patient(clinic, "Sofia Bennett", "sofia@example.test", "(312) 555-0159", 1, 0),
            Patient(clinic, "Mateo Rivera", "mateo@example.test", "(773) 555-0130", 11, 3),
            Patient(clinic, "Grace Wilson", "grace@example.test", "(872) 555-0166", 6, 1),
            Patient(clinic, "Daniel Cho", "daniel@example.test", "(312) 555-0188", 9, 0),
            Patient(clinic, "Nadia Hassan", "nadia@example.test", "(773) 555-0124", 4, 0),
            Patient(clinic, "Henry Davis", "henry@example.test", "(872) 555-0192", 13, 2),
            Patient(clinic, "Zoe Campbell", "zoe@example.test", "(312) 555-0139", 3, 0)
        };

        db.AddRange(clinic);
        db.AddRange(locations);
        db.AddRange(providers);
        db.AddRange(visitTypes);
        db.AddRange(patients);
        await db.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        var appointments = new List<Appointment>
        {
            await MakeAppointmentAsync(clinic, locations[0], providers[3], visitTypes[1], patients[14], now.AddMinutes(-85), now.AddDays(-12), AppointmentStatus.Completed, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[4], visitTypes[4], patients[12], now.AddMinutes(-35), now.AddDays(-2), AppointmentStatus.NoShow, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[0], visitTypes[0], patients[2], now.AddMinutes(30), now.AddDays(-29), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[2], visitTypes[1], patients[1], now.AddMinutes(70), now.AddDays(-5), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[1], visitTypes[2], patients[0], now.AddMinutes(115), now.AddDays(-25), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[0], visitTypes[3], patients[3], now.AddMinutes(175), now.AddDays(-12), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[2], visitTypes[4], patients[4], now.AddMinutes(245), now.AddDays(-3), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[3], visitTypes[0], patients[5], now.AddMinutes(310), now.AddDays(-35), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[4], visitTypes[4], patients[6], now.AddMinutes(365), now.AddDays(-1), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[0], visitTypes[0], patients[7], now.AddDays(1).AddMinutes(45), now.AddDays(-21), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[1], visitTypes[2], patients[8], now.AddDays(1).AddMinutes(105), now.AddDays(-14), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[2], visitTypes[1], patients[9], now.AddDays(1).AddMinutes(170), now.AddDays(-4), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[3], visitTypes[3], patients[10], now.AddDays(2).AddMinutes(90), now.AddDays(-32), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[4], visitTypes[4], patients[11], now.AddDays(2).AddMinutes(155), now.AddDays(-2), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[0], visitTypes[1], patients[13], now.AddDays(3).AddMinutes(80), now.AddDays(-9), AppointmentStatus.Confirmed, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[1], visitTypes[2], patients[15], now.AddDays(4).AddMinutes(120), now.AddDays(-18), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[1], providers[2], visitTypes[0], patients[16], now.AddDays(5).AddMinutes(75), now.AddDays(-40), AppointmentStatus.Scheduled, scorer),
            await MakeAppointmentAsync(clinic, locations[0], providers[3], visitTypes[1], patients[17], now.AddDays(6).AddMinutes(135), now.AddDays(-8), AppointmentStatus.Confirmed, scorer)
        };

        var pendingSource = await MakeAppointmentAsync(clinic, locations[0], providers[3], visitTypes[1], patients[10], now.AddDays(1).AddHours(4), now.AddDays(-7), AppointmentStatus.Cancelled, scorer);
        var acceptedSource = await MakeAppointmentAsync(clinic, locations[1], providers[2], visitTypes[4], patients[6], now.AddDays(-5), now.AddDays(-8), AppointmentStatus.Cancelled, scorer);
        var acceptedReplacement = await MakeAppointmentAsync(clinic, locations[1], providers[2], visitTypes[4], patients[11], acceptedSource.StartsAtUtc, now.AddDays(-5), AppointmentStatus.Completed, scorer);
        var declinedSource = await MakeAppointmentAsync(clinic, locations[0], providers[0], visitTypes[0], patients[8], now.AddDays(-3), now.AddDays(-18), AppointmentStatus.Cancelled, scorer);
        appointments.AddRange([pendingSource, acceptedSource, acceptedReplacement, declinedSource]);
        db.Appointments.AddRange(appointments);

        var waitlist = new[]
        {
            Waitlist(clinic, patients[5], visitTypes[0], providers[0], now, now.AddDays(14), now.AddDays(-6)),
            Waitlist(clinic, patients[4], visitTypes[1], null, now, now.AddDays(10), now.AddDays(-4)),
            Waitlist(clinic, patients[3], visitTypes[2], providers[1], now.AddDays(1), now.AddDays(21), now.AddDays(-3)),
            Waitlist(clinic, patients[9], visitTypes[3], providers[3], now, now.AddDays(28), now.AddDays(-2)),
            Waitlist(clinic, patients[12], visitTypes[0], null, now, now.AddDays(16), now.AddHours(-30)),
            Waitlist(clinic, patients[16], visitTypes[4], providers[4], now, now.AddDays(7), now.AddHours(-18)),
            Waitlist(clinic, patients[10], visitTypes[1], providers[3], now, now.AddDays(14), now.AddDays(-5), WaitlistStatus.Offered),
            Waitlist(clinic, patients[11], visitTypes[4], providers[2], now.AddDays(-7), now, now.AddDays(-9), WaitlistStatus.Booked)
        };
        db.WaitlistEntries.AddRange(waitlist);

        db.SlotOffers.AddRange(
            new SlotOffer
            {
                ClinicId = clinic.Id,
                WaitlistEntryId = waitlist[6].Id,
                SourceAppointmentId = pendingSource.Id,
                ProviderId = pendingSource.ProviderId,
                LocationId = pendingSource.LocationId,
                VisitTypeId = pendingSource.VisitTypeId,
                StartsAtUtc = pendingSource.StartsAtUtc,
                EndsAtUtc = pendingSource.EndsAtUtc,
                ExpiresAtUtc = now.AddMinutes(22)
            },
            new SlotOffer
            {
                ClinicId = clinic.Id,
                WaitlistEntryId = waitlist[7].Id,
                SourceAppointmentId = acceptedSource.Id,
                ProviderId = acceptedSource.ProviderId,
                LocationId = acceptedSource.LocationId,
                VisitTypeId = acceptedSource.VisitTypeId,
                StartsAtUtc = acceptedSource.StartsAtUtc,
                EndsAtUtc = acceptedSource.EndsAtUtc,
                ExpiresAtUtc = now.AddDays(-5).AddMinutes(30),
                Status = OfferStatus.Accepted,
                CreatedAtUtc = now.AddDays(-5),
                RespondedAtUtc = now.AddDays(-5).AddMinutes(8)
            },
            new SlotOffer
            {
                ClinicId = clinic.Id,
                WaitlistEntryId = waitlist[0].Id,
                SourceAppointmentId = declinedSource.Id,
                ProviderId = declinedSource.ProviderId,
                LocationId = declinedSource.LocationId,
                VisitTypeId = declinedSource.VisitTypeId,
                StartsAtUtc = declinedSource.StartsAtUtc,
                EndsAtUtc = declinedSource.EndsAtUtc,
                ExpiresAtUtc = now.AddDays(-3).AddMinutes(30),
                Status = OfferStatus.Declined,
                CreatedAtUtc = now.AddDays(-3),
                RespondedAtUtc = now.AddDays(-3).AddMinutes(12)
            });

        db.UserSessions.AddRange(
            DemoSession(admin.Id, "Microsoft Edge · Clinic workstation", "10.20.4.18", now.AddHours(-3), now.AddDays(5), "seed-active-session"),
            DemoSession(admin.Id, "Chrome · Previous laptop", "10.20.7.44", now.AddDays(-12), now.AddDays(-1), "seed-expired-session"));

        db.DemoEmails.AddRange(
            Email(admin.Email!, "Welcome to the AccessFlow local demo", $"Your PostgreSQL-backed workspace is ready. Signed in as {admin.FullName}.", now.AddDays(-7)),
            Email(SchedulerEmail, "Daily access summary", "Six waitlist patients are currently eligible and one recovered-slot offer is pending.", now.AddDays(-1)),
            Email(admin.Email!, "New session detected", "A synthetic clinic workstation signed in to the local administrator account.", now.AddHours(-3)),
            Email(ClinicianEmail, "Attendance outreach ready", "Two higher-risk synthetic appointments are ready for staff review.", now.AddMinutes(-45)),
            Email(admin.Email!, "PostgreSQL migration complete", "The local demo now uses PostgreSQL with EF Core migrations and isolated PostgreSQL integration-test databases.", now.AddMinutes(-10)));

        await db.SaveChangesAsync();
    }

    private static PatientProfile Patient(Clinic clinic, string name, string email, string phone, int priorAppointments, int priorNoShows, string? userId = null) => new()
    {
        Clinic = clinic,
        UserId = userId,
        FullName = name,
        Email = email,
        Phone = phone,
        PriorAppointments = priorAppointments,
        PriorNoShows = priorNoShows
    };

    private static WaitlistEntry Waitlist(Clinic clinic, PatientProfile patient, VisitType visitType, Provider? preferredProvider, DateTimeOffset earliest, DateTimeOffset latest, DateTimeOffset created, WaitlistStatus status = WaitlistStatus.Active) => new()
    {
        ClinicId = clinic.Id,
        PatientId = patient.Id,
        VisitTypeId = visitType.Id,
        PreferredProviderId = preferredProvider?.Id,
        EarliestAtUtc = earliest,
        LatestAtUtc = latest,
        CreatedAtUtc = created,
        Status = status
    };

    private static UserSession DemoSession(string userId, string device, string ipAddress, DateTimeOffset created, DateTimeOffset expires, string token) => new()
    {
        UserId = userId,
        Device = device,
        IpAddress = ipAddress,
        CreatedAtUtc = created,
        LastSeenAtUtc = created.AddMinutes(15),
        ExpiresAtUtc = expires,
        TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))
    };

    private static DemoEmailMessage Email(string recipient, string subject, string body, DateTimeOffset created) => new()
    {
        Recipient = recipient,
        Subject = subject,
        Body = body,
        CreatedAtUtc = created
    };

    private static async Task<Appointment> MakeAppointmentAsync(
        Clinic clinic,
        Location location,
        Provider provider,
        VisitType visitType,
        PatientProfile patient,
        DateTimeOffset start,
        DateTimeOffset booked,
        AppointmentStatus status,
        IRiskScoringService scorer)
    {
        var confirmed = status == AppointmentStatus.Confirmed;
        var score = await scorer.ScoreAsync(booked, start, patient.PriorAppointments, patient.PriorNoShows, confirmed);
        return new Appointment
        {
            ClinicId = clinic.Id,
            LocationId = location.Id,
            ProviderId = provider.Id,
            VisitTypeId = visitType.Id,
            PatientId = patient.Id,
            StartsAtUtc = start,
            EndsAtUtc = start.AddMinutes(visitType.DurationMinutes),
            BookedAtUtc = booked,
            Status = status,
            ConfirmedAtUtc = confirmed ? DateTimeOffset.UtcNow.AddDays(-1) : null,
            CancelledAtUtc = status == AppointmentStatus.Cancelled ? DateTimeOffset.UtcNow.AddHours(-1) : null,
            CancellationReason = status == AppointmentStatus.Cancelled ? "Synthetic demo cancellation" : null,
            RiskProbability = score.Probability,
            RiskLevel = score.Level,
            RiskModelVersion = score.ModelVersion,
            RiskFactorsJson = JsonSerializer.Serialize(score.Factors)
        };
    }

    private static async Task<ApplicationUser> EnsureUserAsync(UserManager<ApplicationUser> manager, string fullName, string email, params string[] roles)
    {
        var user = await manager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser { FullName = fullName, UserName = email, Email = email, EmailConfirmed = true };
            EnsureSucceeded(await manager.CreateAsync(user, DemoPassword), $"create user {email}");
        }

        foreach (var role in roles)
        {
            if (!await manager.IsInRoleAsync(user, role))
            {
                EnsureSucceeded(await manager.AddToRoleAsync(user, role), $"add {email} to {role}");
            }
        }

        return user;
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Could not {operation}: {string.Join(", ", result.Errors.Select(x => x.Description))}");
        }
    }
}
