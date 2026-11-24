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
    public const string PatientEmail = "patient@accessflow.local";
    public const string DemoPassword = "AccessFlow!2026";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccessFlowDbContext>();
        await db.Database.EnsureCreatedAsync();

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
        var patientUser = await EnsureUserAsync(userManager, "Jordan Lee", PatientEmail, "Patient");

        if (await db.Clinics.AnyAsync())
        {
            return;
        }

        var clinic = new Clinic { Name = "Northstar Community Clinic" };
        var location = new Location
        {
            Clinic = clinic,
            Name = "Oak Street Center",
            Address = "2400 Oak Street, Chicago, IL"
        };
        var providers = new[]
        {
            new Provider { Clinic = clinic, Name = "Dr. Maya Chen", Specialty = "Family medicine", Initials = "MC", AccentColor = "#0d766e" },
            new Provider { Clinic = clinic, Name = "Dr. Theo Brooks", Specialty = "Behavioral health", Initials = "TB", AccentColor = "#b45b3e" },
            new Provider { Clinic = clinic, Name = "Nina Alvarez, NP", Specialty = "Primary care", Initials = "NA", AccentColor = "#5367a5" }
        };
        var visitTypes = new[]
        {
            new VisitType { Clinic = clinic, Name = "New patient visit", DurationMinutes = 45 },
            new VisitType { Clinic = clinic, Name = "Follow-up", DurationMinutes = 30 },
            new VisitType { Clinic = clinic, Name = "Behavioral health", DurationMinutes = 50 }
        };
        var patients = new[]
        {
            new PatientProfile { Clinic = clinic, UserId = patientUser.Id, FullName = "Jordan Lee", Email = PatientEmail, Phone = "(312) 555-0142", PriorAppointments = 9, PriorNoShows = 2 },
            new PatientProfile { Clinic = clinic, FullName = "Elena Garcia", Email = "elena@example.test", Phone = "(312) 555-0118", PriorAppointments = 6, PriorNoShows = 0 },
            new PatientProfile { Clinic = clinic, FullName = "Marcus Reed", Email = "marcus@example.test", Phone = "(773) 555-0161", PriorAppointments = 4, PriorNoShows = 2 },
            new PatientProfile { Clinic = clinic, FullName = "Priya Shah", Email = "priya@example.test", Phone = "(872) 555-0127", PriorAppointments = 12, PriorNoShows = 1 },
            new PatientProfile { Clinic = clinic, FullName = "Owen Wright", Email = "owen@example.test", Phone = "(312) 555-0199", PriorAppointments = 2, PriorNoShows = 0 },
            new PatientProfile { Clinic = clinic, FullName = "Fatima Noor", Email = "fatima@example.test", Phone = "(773) 555-0104", PriorAppointments = 7, PriorNoShows = 1 }
        };

        db.AddRange(clinic, location);
        db.AddRange(providers);
        db.AddRange(visitTypes);
        db.AddRange(patients);
        await db.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        var seedAppointments = new[]
        {
            await MakeAppointmentAsync(clinic, location, providers[0], visitTypes[0], patients[2], now.AddMinutes(35), now.AddDays(-29), false, scorer),
            await MakeAppointmentAsync(clinic, location, providers[2], visitTypes[1], patients[1], now.AddHours(1.6), now.AddDays(-5), true, scorer),
            await MakeAppointmentAsync(clinic, location, providers[1], visitTypes[2], patients[0], now.AddHours(2.8), now.AddDays(-25), false, scorer),
            await MakeAppointmentAsync(clinic, location, providers[0], visitTypes[1], patients[3], now.AddHours(4.2), now.AddDays(-12), true, scorer),
            await MakeAppointmentAsync(clinic, location, providers[2], visitTypes[1], patients[4], now.AddHours(5.1), now.AddDays(-3), false, scorer),
            await MakeAppointmentAsync(clinic, location, providers[0], visitTypes[0], patients[5], now.AddDays(1).AddHours(1), now.AddDays(-35), false, scorer)
        };
        db.Appointments.AddRange(seedAppointments);

        db.WaitlistEntries.AddRange(
            new WaitlistEntry { ClinicId = clinic.Id, PatientId = patients[5].Id, VisitTypeId = visitTypes[0].Id, PreferredProviderId = providers[0].Id, EarliestAtUtc = now, LatestAtUtc = now.AddDays(14), CreatedAtUtc = now.AddDays(-4) },
            new WaitlistEntry { ClinicId = clinic.Id, PatientId = patients[4].Id, VisitTypeId = visitTypes[1].Id, EarliestAtUtc = now, LatestAtUtc = now.AddDays(10), CreatedAtUtc = now.AddDays(-2) },
            new WaitlistEntry { ClinicId = clinic.Id, PatientId = patients[3].Id, VisitTypeId = visitTypes[2].Id, PreferredProviderId = providers[1].Id, EarliestAtUtc = now.AddDays(1), LatestAtUtc = now.AddDays(21), CreatedAtUtc = now.AddHours(-8) });

        db.DemoEmails.Add(new DemoEmailMessage
        {
            Recipient = admin.Email!,
            Subject = "Welcome to the AccessFlow local demo",
            Body = $"Your local workspace is ready. Signed in as {admin.FullName}."
        });

        await db.SaveChangesAsync();
    }

    private static async Task<Appointment> MakeAppointmentAsync(Clinic clinic, Location location, Provider provider, VisitType visitType, PatientProfile patient, DateTimeOffset start, DateTimeOffset booked, bool confirmed, IRiskScoringService scorer)
    {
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
            Status = confirmed ? AppointmentStatus.Confirmed : AppointmentStatus.Scheduled,
            ConfirmedAtUtc = confirmed ? DateTimeOffset.UtcNow.AddDays(-1) : null,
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
