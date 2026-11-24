using System.Text.Json;
using AccessFlow.Application;
using AccessFlow.Contracts;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AccessFlow.Api.Endpoints;

internal static class SchedulingEndpoints
{
    internal static void Map(RouteGroupBuilder operations)
    {
        operations.MapPost("/appointments", CreateAppointmentAsync).RequireAuthorization("ClinicOperations");
        operations.MapPost("/appointments/{id:guid}/confirm", ConfirmAppointmentAsync).RequireAuthorization("ClinicOperations");
        operations.MapPost("/appointments/{id:guid}/cancel", CancelAppointmentAsync).RequireAuthorization("ClinicOperations");
        operations.MapPost("/waitlist", CreateWaitlistAsync).RequireAuthorization("ClinicOperations");
    }

    private static async Task<IResult> CreateAppointmentAsync(
        CreateAppointmentRequest request,
        AccessFlowDbContext db,
        IRiskScoringService scorer)
    {
        var provider = await db.Providers.FirstOrDefaultAsync(x => x.Id == request.ProviderId);
        var visitType = await db.VisitTypes.FirstOrDefaultAsync(x => x.Id == request.VisitTypeId);
        var location = await db.Locations.OrderBy(x => x.Name).FirstAsync();
        if (provider is null || visitType is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["appointment"] = ["Provider or visit type is invalid."] });
        }
        if (request.StartsAtUtc <= DateTimeOffset.UtcNow)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["startsAtUtc"] = ["Choose a future time."] });
        }

        var endsAt = request.StartsAtUtc.AddMinutes(visitType.DurationMinutes);
        var providerAppointments = await db.Appointments
            .Where(x => x.ProviderId == provider.Id && x.Status != AppointmentStatus.Cancelled)
            .ToListAsync();
        var collision = providerAppointments.Any(x => x.StartsAtUtc < endsAt && x.EndsAtUtc > request.StartsAtUtc);
        if (collision)
        {
            return Results.Conflict(new { message = "That provider already has an appointment during this time." });
        }

        var normalizedEmail = request.PatientEmail.Trim().ToLowerInvariant();
        var patient = await db.Patients.FirstOrDefaultAsync(x => x.ClinicId == provider.ClinicId && x.Email == normalizedEmail);
        if (patient is null)
        {
            patient = new PatientProfile
            {
                ClinicId = provider.ClinicId,
                FullName = request.PatientName.Trim(),
                Email = normalizedEmail,
                Phone = request.PatientPhone
            };
            db.Patients.Add(patient);
        }

        var bookedAt = DateTimeOffset.UtcNow;
        var score = await scorer.ScoreAsync(bookedAt, request.StartsAtUtc, patient.PriorAppointments, patient.PriorNoShows, false);
        var appointment = new Appointment
        {
            ClinicId = provider.ClinicId,
            LocationId = location.Id,
            ProviderId = provider.Id,
            VisitTypeId = visitType.Id,
            Patient = patient,
            StartsAtUtc = request.StartsAtUtc,
            EndsAtUtc = endsAt,
            BookedAtUtc = bookedAt,
            RiskProbability = score.Probability,
            RiskLevel = score.Level,
            RiskModelVersion = score.ModelVersion,
            RiskFactorsJson = JsonSerializer.Serialize(score.Factors)
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        await db.Entry(appointment).Reference(x => x.Provider).LoadAsync();
        await db.Entry(appointment).Reference(x => x.VisitType).LoadAsync();
        await db.Entry(appointment).Reference(x => x.Location).LoadAsync();
        return Results.Created($"/api/appointments/{appointment.Id}", ApiMapping.ToResponse(appointment));
    }

    private static async Task<IResult> ConfirmAppointmentAsync(
        Guid id,
        AccessFlowDbContext db,
        IRiskScoringService scorer)
    {
        var appointment = await db.Appointments.Include(x => x.Patient).SingleOrDefaultAsync(x => x.Id == id);
        if (appointment is null) return Results.NotFound();
        if (appointment.Status is AppointmentStatus.Cancelled or AppointmentStatus.Completed or AppointmentStatus.NoShow)
        {
            return Results.Conflict(new { message = "This appointment can no longer be confirmed." });
        }

        appointment.Status = AppointmentStatus.Confirmed;
        appointment.ConfirmedAtUtc = DateTimeOffset.UtcNow;
        ApiMapping.ApplyRisk(appointment, await scorer.ScoreAsync(
            appointment.BookedAtUtc,
            appointment.StartsAtUtc,
            appointment.Patient!.PriorAppointments,
            appointment.Patient.PriorNoShows,
            true));
        await db.SaveChangesAsync();
        return Results.Ok(new MessageResponse("Appointment confirmed and risk score refreshed."));
    }

    private static async Task<IResult> CancelAppointmentAsync(Guid id, CancelAppointmentRequest request, AccessFlowDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var appointment = await db.Appointments.SingleOrDefaultAsync(x => x.Id == id);
        if (appointment is null) return Results.NotFound();
        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            return Results.Ok(new MessageResponse("Appointment was already cancelled."));
        }
        if (appointment.Status is AppointmentStatus.Completed or AppointmentStatus.NoShow)
        {
            return Results.Conflict(new { message = "A completed visit cannot be cancelled." });
        }

        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancelledAtUtc = DateTimeOffset.UtcNow;
        appointment.CancellationReason = string.IsNullOrWhiteSpace(request.Reason) ? "Not specified" : request.Reason.Trim();
        var candidates = await db.WaitlistEntries
            .Where(x => x.ClinicId == appointment.ClinicId
                && x.Status == WaitlistStatus.Active
                && x.VisitTypeId == appointment.VisitTypeId
                && (x.PreferredProviderId == null || x.PreferredProviderId == appointment.ProviderId))
            .ToListAsync();
        var match = candidates
            .Where(x => x.EarliestAtUtc <= appointment.StartsAtUtc && x.LatestAtUtc >= appointment.StartsAtUtc)
            .OrderBy(x => x.CreatedAtUtc)
            .FirstOrDefault();

        string message;
        if (match is not null)
        {
            match.Status = WaitlistStatus.Offered;
            db.SlotOffers.Add(new SlotOffer
            {
                ClinicId = appointment.ClinicId,
                WaitlistEntryId = match.Id,
                SourceAppointmentId = appointment.Id,
                ProviderId = appointment.ProviderId,
                LocationId = appointment.LocationId,
                VisitTypeId = appointment.VisitTypeId,
                StartsAtUtc = appointment.StartsAtUtc,
                EndsAtUtc = appointment.EndsAtUtc,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(30)
            });
            message = "Appointment cancelled. The recovered slot was offered to the best waitlist match.";
        }
        else
        {
            message = "Appointment cancelled. No eligible waitlist match was found.";
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Results.Ok(new MessageResponse(message));
    }

    private static async Task<IResult> CreateWaitlistAsync(CreateWaitlistRequest request, AccessFlowDbContext db)
    {
        if (request.LatestAtUtc <= request.EarliestAtUtc || request.LatestAtUtc <= DateTimeOffset.UtcNow)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["dateRange"] = ["Choose a valid future date range."] });
        }

        var visitType = await db.VisitTypes.FirstOrDefaultAsync(x => x.Id == request.VisitTypeId);
        if (visitType is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["visitTypeId"] = ["Visit type is invalid."] });
        }

        var normalizedEmail = request.PatientEmail.Trim().ToLowerInvariant();
        var patient = await db.Patients.FirstOrDefaultAsync(x => x.ClinicId == visitType.ClinicId && x.Email == normalizedEmail);
        if (patient is null)
        {
            patient = new PatientProfile
            {
                ClinicId = visitType.ClinicId,
                FullName = request.PatientName.Trim(),
                Email = normalizedEmail,
                Phone = request.PatientPhone
            };
            db.Patients.Add(patient);
        }

        if (patient.Id != Guid.Empty && await db.WaitlistEntries.AnyAsync(x =>
                x.PatientId == patient.Id && x.VisitTypeId == request.VisitTypeId && x.Status == WaitlistStatus.Active))
        {
            return Results.Conflict(new { message = "This patient already has an active waitlist request for that visit type." });
        }

        var entry = new WaitlistEntry
        {
            ClinicId = visitType.ClinicId,
            Patient = patient,
            VisitTypeId = request.VisitTypeId,
            PreferredProviderId = request.PreferredProviderId,
            EarliestAtUtc = request.EarliestAtUtc,
            LatestAtUtc = request.LatestAtUtc
        };
        db.WaitlistEntries.Add(entry);
        await db.SaveChangesAsync();
        return Results.Created($"/api/waitlist/{entry.Id}", new { entry.Id });
    }
}
