using AccessFlow.Application;
using AccessFlow.Contracts;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AccessFlow.Api.Endpoints;

internal static class OperationsEndpoints
{
    internal static void Map(WebApplication app)
    {
        var operations = app.MapGroup("/api").RequireAuthorization("ClinicStaff");
        operations.MapGet("/dashboard", DashboardAsync);
        operations.MapGet("/providers", ProvidersAsync);
        operations.MapGet("/visit-types", VisitTypesAsync);
        operations.MapGet("/model/status", ModelStatusAsync);
        SchedulingEndpoints.Map(operations);
    }

    private static async Task<IResult> DashboardAsync(AccessFlowDbContext db)
    {
        await ApiMapping.ExpireOffersAsync(db);
        var now = DateTimeOffset.UtcNow;
        var appointmentCandidates = await db.Appointments
            .AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.Provider)
            .Include(x => x.VisitType)
            .Include(x => x.Location)
            .Where(x => x.Status != AppointmentStatus.Cancelled)
            .ToListAsync();
        var appointments = appointmentCandidates
            .Where(x => x.StartsAtUtc >= now.AddHours(-2) && x.StartsAtUtc <= now.AddDays(7))
            .OrderBy(x => x.StartsAtUtc)
            .ToList();
        var waitlistCandidates = await db.WaitlistEntries
            .AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.VisitType)
            .Include(x => x.PreferredProvider)
            .Where(x => x.Status == WaitlistStatus.Active || x.Status == WaitlistStatus.Offered)
            .ToListAsync();
        var waitlist = waitlistCandidates.OrderBy(x => x.CreatedAtUtc).ToList();
        var offerCandidates = await db.SlotOffers
            .AsNoTracking()
            .Include(x => x.WaitlistEntry)!.ThenInclude(x => x!.Patient)
            .Where(x => x.Status == OfferStatus.Pending)
            .ToListAsync();
        var offers = offerCandidates.OrderBy(x => x.ExpiresAtUtc).ToList();
        var providers = await db.Providers.AsNoTracking().ToDictionaryAsync(x => x.Id);
        var visitTypes = await db.VisitTypes.AsNoTracking().ToDictionaryAsync(x => x.Id);
        var clinicName = await db.Clinics.OrderBy(x => x.Name).Select(x => x.Name).FirstAsync();

        var endToday = now.Date.AddDays(1);
        var today = appointments.Where(x => x.StartsAtUtc < endToday).ToList();
        var acceptedOffers = await db.SlotOffers.AsNoTracking().Where(x => x.Status == OfferStatus.Accepted).ToListAsync();
        var recovered = acceptedOffers.Count(x => x.RespondedAtUtc >= now.AddDays(-30));
        var expectedAttendance = today.Count == 0 ? 1 : today.Average(x => 1 - x.RiskProbability);
        var metrics = new DashboardMetricsResponse(
            today.Count,
            today.Count(x => x.RiskLevel == RiskLevel.High),
            waitlist.Count(x => x.Status == WaitlistStatus.Active),
            recovered,
            Math.Round(expectedAttendance * 100, 1),
            offers.Count);

        return Results.Ok(new DashboardResponse(
            clinicName,
            now,
            metrics,
            appointments.Select(ApiMapping.ToResponse).ToList(),
            waitlist.Select(ApiMapping.ToResponse).ToList(),
            offers.Select(x => ApiMapping.ToResponse(x, providers[x.ProviderId].Name, visitTypes[x.VisitTypeId].Name)).ToList()));
    }

    private static async Task<IResult> ProvidersAsync(AccessFlowDbContext db) => Results.Ok(await db.Providers
        .AsNoTracking().OrderBy(x => x.Name)
        .Select(x => new ProviderResponse(x.Id, x.Name, x.Specialty, x.Initials, x.AccentColor))
        .ToListAsync());

    private static async Task<IResult> VisitTypesAsync(AccessFlowDbContext db) => Results.Ok(await db.VisitTypes
        .AsNoTracking().OrderBy(x => x.Name)
        .Select(x => new VisitTypeResponse(x.Id, x.Name, x.DurationMinutes))
        .ToListAsync());

    private static async Task<IResult> ModelStatusAsync(IModelStatusService statusService, CancellationToken cancellationToken)
    {
        var status = await statusService.GetStatusAsync(cancellationToken);
        return Results.Ok(new ModelStatusResponse(status.Available, status.ModelVersion, status.ServingMode, status.Detail));
    }
}
