using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AccessFlow.Application;
using AccessFlow.Contracts;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Identity;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AccessFlow.Api.Endpoints;

internal static class ApiMapping
{
    internal static AppointmentResponse ToResponse(Appointment appointment)
    {
        var factors = JsonSerializer.Deserialize<List<RiskFactor>>(appointment.RiskFactorsJson) ?? [];
        return new AppointmentResponse(
            appointment.Id,
            appointment.Patient!.FullName,
            appointment.Patient.Email,
            appointment.Provider!.Name,
            appointment.Provider.Initials,
            appointment.Provider.AccentColor,
            appointment.VisitType!.Name,
            appointment.Location!.Name,
            appointment.StartsAtUtc,
            appointment.EndsAtUtc,
            appointment.Status.ToString(),
            appointment.RiskProbability,
            appointment.RiskLevel.ToString(),
            appointment.RiskModelVersion,
            factors.Select(x => new RiskFactorResponse(x.Label, x.Impact, x.Detail)).ToList());
    }

    internal static WaitlistResponse ToResponse(WaitlistEntry entry) => new(
        entry.Id, entry.Patient!.FullName, entry.VisitType!.Name, entry.PreferredProvider?.Name,
        entry.EarliestAtUtc, entry.LatestAtUtc, entry.Status.ToString(), entry.CreatedAtUtc);

    internal static OfferResponse ToResponse(SlotOffer offer, string providerName, string visitType) => new(
        offer.Id, offer.WaitlistEntry!.Patient!.FullName, providerName, visitType, offer.StartsAtUtc,
        offer.ExpiresAtUtc, offer.Status.ToString(), offer.PublicToken);

    internal static void ApplyRisk(Appointment appointment, RiskScore score)
    {
        appointment.RiskProbability = score.Probability;
        appointment.RiskLevel = score.Level;
        appointment.RiskModelVersion = score.ModelVersion;
        appointment.RiskFactorsJson = JsonSerializer.Serialize(score.Factors);
    }

    internal static async Task<UserResponse> ToResponseAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var roles = await manager.GetRolesAsync(user);
        return new UserResponse(user.Id, user.FullName, user.Email!, roles.ToList());
    }

    internal static async Task ExpireOffersAsync(AccessFlowDbContext db)
    {
        var pending = await db.SlotOffers.Include(x => x.WaitlistEntry)
            .Where(x => x.Status == OfferStatus.Pending)
            .ToListAsync();
        var expired = pending.Where(x => x.ExpiresAtUtc <= DateTimeOffset.UtcNow).ToList();
        foreach (var offer in expired)
        {
            offer.Status = OfferStatus.Expired;
            if (offer.WaitlistEntry is not null) offer.WaitlistEntry.Status = WaitlistStatus.Active;
        }
        if (expired.Count > 0) await db.SaveChangesAsync();
    }
}

internal static class SessionManager
{
    internal static async Task IssueAsync(HttpContext context, AccessFlowDbContext db, string userId, bool persistent)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.UserSessions.Add(new UserSession
        {
            UserId = userId,
            TokenHash = Hash(token),
            Device = ParseDevice(context.Request.Headers.UserAgent.ToString()),
            IpAddress = context.Connection.RemoteIpAddress?.ToString() ?? "local",
            ExpiresAtUtc = DateTimeOffset.UtcNow.Add(persistent ? TimeSpan.FromDays(30) : TimeSpan.FromHours(12))
        });
        await db.SaveChangesAsync();
        context.Response.Cookies.Append("afsid", token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            Expires = persistent ? DateTimeOffset.UtcNow.AddDays(30) : null
        });
    }

    internal static async Task<bool> ValidateAndTouchAsync(HttpContext context)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || !context.Request.Cookies.TryGetValue("afsid", out var token)) return false;

        var db = context.RequestServices.GetRequiredService<AccessFlowDbContext>();
        var tokenHash = Hash(token);
        var session = await db.UserSessions.SingleOrDefaultAsync(x => x.TokenHash == tokenHash);
        if (session is null
            || session.UserId != userId
            || session.RevokedAtUtc is not null
            || session.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return false;
        }

        if (session.LastSeenAtUtc < DateTimeOffset.UtcNow.AddMinutes(-1))
        {
            session.LastSeenAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        return true;
    }

    internal static async Task RevokeCurrentAsync(HttpContext context, AccessFlowDbContext db)
    {
        if (!context.Request.Cookies.TryGetValue("afsid", out var token)) return;
        var hash = Hash(token);
        var session = await db.UserSessions.SingleOrDefaultAsync(x => x.TokenHash == hash);
        if (session is not null)
        {
            session.RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string ParseDevice(string userAgent)
    {
        if (userAgent.Contains("Edg/", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
        if (userAgent.Contains("Chrome/", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (userAgent.Contains("Firefox/", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (userAgent.Contains("Safari/", StringComparison.OrdinalIgnoreCase)) return "Safari";
        return "Local browser";
    }
}
