using System.Text.Json;
using AccessFlow.Application;
using AccessFlow.Contracts;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AccessFlow.Api.Endpoints;

internal static class PublicEndpoints
{
    internal static void Map(WebApplication app)
    {
        app.MapPost("/api/offers/{token}/accept", AcceptOfferAsync).WithTags("Waitlist offers");
        app.MapPost("/api/offers/{token}/decline", DeclineOfferAsync).WithTags("Waitlist offers");
        app.MapGet("/api/demo/inbox", DemoInboxAsync).RequireAuthorization("ClinicStaff").WithTags("Local demo");
        app.MapGet("/api/health", () => Results.Ok(new HealthResponse("healthy", "0.1.0-local", DateTimeOffset.UtcNow)))
            .WithTags("System");
    }

    private static async Task<IResult> AcceptOfferAsync(string token, AccessFlowDbContext db, IRiskScoringService scorer)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var offer = await db.SlotOffers
            .Include(x => x.WaitlistEntry)!.ThenInclude(x => x!.Patient)
            .SingleOrDefaultAsync(x => x.PublicToken == token);
        if (offer is null) return Results.NotFound();
        if (offer.Status == OfferStatus.Accepted)
        {
            return Results.Ok(new MessageResponse("This slot is already booked for you."));
        }
        if (offer.Status != OfferStatus.Pending || offer.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            offer.Status = OfferStatus.Expired;
            if (offer.WaitlistEntry is not null) offer.WaitlistEntry.Status = WaitlistStatus.Active;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Conflict(new { message = "This offer has expired. Your waitlist request is active again." });
        }

        var occupied = await db.Appointments.AnyAsync(x =>
            x.ProviderId == offer.ProviderId
            && x.Status != AppointmentStatus.Cancelled
            && x.StartsAtUtc < offer.EndsAtUtc
            && x.EndsAtUtc > offer.StartsAtUtc);
        if (occupied)
        {
            offer.Status = OfferStatus.Expired;
            offer.WaitlistEntry!.Status = WaitlistStatus.Active;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Conflict(new { message = "The slot was just taken. Your waitlist request is active again." });
        }

        var patient = offer.WaitlistEntry!.Patient!;
        var score = await scorer.ScoreAsync(DateTimeOffset.UtcNow, offer.StartsAtUtc, patient.PriorAppointments, patient.PriorNoShows, true);
        db.Appointments.Add(new Appointment
        {
            ClinicId = offer.ClinicId,
            LocationId = offer.LocationId,
            ProviderId = offer.ProviderId,
            VisitTypeId = offer.VisitTypeId,
            PatientId = patient.Id,
            StartsAtUtc = offer.StartsAtUtc,
            EndsAtUtc = offer.EndsAtUtc,
            Status = AppointmentStatus.Confirmed,
            ConfirmedAtUtc = DateTimeOffset.UtcNow,
            RiskProbability = score.Probability,
            RiskLevel = score.Level,
            RiskModelVersion = score.ModelVersion,
            RiskFactorsJson = JsonSerializer.Serialize(score.Factors)
        });
        offer.Status = OfferStatus.Accepted;
        offer.RespondedAtUtc = DateTimeOffset.UtcNow;
        offer.WaitlistEntry.Status = WaitlistStatus.Booked;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (IsScheduleCollision(exception))
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();

            var conflictedOffer = await db.SlotOffers
                .Include(x => x.WaitlistEntry)
                .SingleAsync(x => x.PublicToken == token);
            conflictedOffer.Status = OfferStatus.Expired;
            conflictedOffer.RespondedAtUtc = DateTimeOffset.UtcNow;
            conflictedOffer.WaitlistEntry!.Status = WaitlistStatus.Active;
            await db.SaveChangesAsync();
            return Results.Conflict(new { message = "The slot was just taken. Your waitlist request is active again." });
        }
        await transaction.CommitAsync();
        return Results.Ok(new MessageResponse("Slot accepted and appointment confirmed."));
    }

    private static async Task<IResult> DeclineOfferAsync(string token, AccessFlowDbContext db)
    {
        var offer = await db.SlotOffers.Include(x => x.WaitlistEntry).SingleOrDefaultAsync(x => x.PublicToken == token);
        if (offer is null) return Results.NotFound();
        if (offer.Status == OfferStatus.Pending)
        {
            offer.Status = OfferStatus.Declined;
            offer.RespondedAtUtc = DateTimeOffset.UtcNow;
            offer.WaitlistEntry!.Status = WaitlistStatus.Active;
            await db.SaveChangesAsync();
        }
        return Results.Ok(new MessageResponse("Offer declined. The waitlist request remains active."));
    }

    private static async Task<IResult> DemoInboxAsync(string? email, AccessFlowDbContext db)
    {
        var query = db.DemoEmails.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(email)) query = query.Where(x => x.Recipient == email);
        var messages = await query.OrderByDescending(x => x.CreatedAtUtc).Take(20)
            .Select(x => new DemoEmailResponse(x.Id, x.Recipient, x.Subject, x.Body, x.ActionToken, x.CreatedAtUtc))
            .ToListAsync();
        return Results.Ok(messages);
    }

    private static bool IsScheduleCollision(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && (postgres.SqlState == PostgresErrorCodes.ExclusionViolation
            || postgres.SqlState == PostgresErrorCodes.UniqueViolation
            && postgres.ConstraintName == "IX_Appointments_ProviderId_StartsAtUtc");
}
